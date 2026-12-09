// Copyright (c) Bartlow Enterprises. All rights reserved.
// Builds Objects/<Project>/<Machine>/<Tag> from the config and publishes the
// values the pollers read. Variables are CurrentRead, except tags that pass
// WritePolicy (writesEnabled, writable flag, hard whitelist B10:0 and
// B11:0/0). Those get CurrentWrite, and every write also needs an Operator
// user and the PLC permissive B11:0/1 = 1, and is recorded in the audit log.
//
// Pattern follows UA-.NETStandard 2.0.2 samples/WotCon/FlatTagServer
// (FluentNodeManagerBase, CreateFluentBuilder, RegisterAuthoredNodesAsync,
// CompleteConfigureAsync, SealConfigurationAsync; value updates by setting
// Value/StatusCode/Timestamp and ClearChangeMasks).

using System.Globalization;
using Studio500.Core.Config;
using Studio500.Core.Logging;
using Studio500.Core.Plc;
using Microsoft.Extensions.Logging;
using Opc.Ua;
using Opc.Ua.Server;
using Opc.Ua.Server.Fluent;

namespace Studio500.Server;

public sealed class StudioNodeManagerFactory : IAsyncNodeManagerFactory
{
    public const string NamespaceUri = "urn:bartlow-enterprises:studio500";

    private readonly ProjectConfig _config;
    private readonly ILoggerFactory _loggers;
    private readonly WriteAuditLog _audit;

    public StudioNodeManagerFactory(ProjectConfig config, ILoggerFactory loggers, WriteAuditLog audit)
    {
        // Topics (Dec 2026): outside OPC UA clients see only what the machine's Topics list (or its tag map when it has
        // no Topic). TopicPolicy.Publish makes that the machine's Tags, so the address space and the pollers follow it.
        _config = TopicPolicy.Publish(config);
        _loggers = loggers;
        _audit = audit;
        NamespacesUris = [NamespaceUri];
    }

    public ArrayOf<string> NamespacesUris { get; }

    public ValueTask<IAsyncNodeManager> CreateAsync(
        IServerInternal server,
        ApplicationConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
#pragma warning disable CA2000 // ownership passes to the server
        IAsyncNodeManager nm = new StudioNodeManager(server, _config, _loggers, _audit);
#pragma warning restore CA2000
        return new ValueTask<IAsyncNodeManager>(nm);
    }
}

public sealed class StudioNodeManager : FluentNodeManagerBase, IPollSink
{
    /// <summary>Name of the per-machine diagnostics object. Reserved: no tag may use it.</summary>
    public const string DiagnosticsName = ConfigStore.ReservedMachineChildName;

    private readonly ProjectConfig _config;
    private readonly ILoggerFactory _loggers;
    private readonly ILogger _log;
    private readonly object _updateLock = new();
    // Key: machine name and TagConfig.NodeKey (the browse name, or Topic/browse name for a Topic item).
    private readonly Dictionary<(string Machine, string Tag), BaseVariableState> _tagNodes = new();
    private readonly Dictionary<string, MachineNodes> _machineNodes = new(StringComparer.Ordinal);
    private readonly List<MachinePoller> _pollers = new();
    private readonly Dictionary<string, MachinePoller> _pollerByMachine = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SemaphoreSlim> _writeGates = new(StringComparer.Ordinal);
    private readonly WriteAuditLog _audit;
    private int _writableCount;

    private sealed class MachineNodes
    {
        public BaseVariableState State = null!;
        public BaseVariableState Connected = null!;
        public BaseVariableState LastError = null!;
        public BaseVariableState LastGoodReadUtc = null!;
        public BaseVariableState LastPollMs = null!;
        public BaseVariableState ConsecutiveFailures = null!;
        public BaseVariableState PlcEndpoint = null!;
    }

    public StudioNodeManager(IServerInternal server, ProjectConfig config, ILoggerFactory loggers, WriteAuditLog audit)
        : base(server, StudioNodeManagerFactory.NamespaceUri)
    {
        _config = config;
        _audit = audit;
        _loggers = loggers;
        _log = loggers.CreateLogger<StudioNodeManager>();
    }

    /// <summary>
    /// Stable string NodeIds equal to the browse path, for example
    /// ns=2;s=Example/TestML1400/Example_N7_0. Same approach as FlatTagNodeManager.New.
    /// </summary>
    public override NodeId New(ISystemContext context, NodeState node)
    {
        ushort ns = NamespaceIndexes[0];
        if (node is not null && !node.NodeId.IsNull &&
            (node.NodeId.NamespaceIndex == ns || node is not BaseInstanceState { Parent: not null }))
        {
            return node.NodeId;
        }
        string? name = node?.BrowseName.Name;
        if (string.IsNullOrEmpty(name))
        {
            return base.New(context, node!);
        }
        if (node is BaseInstanceState instance && instance.Parent is NodeState parent &&
            parent.NodeId.NamespaceIndex == ns && parent.NodeId.IdType == IdType.String)
        {
            return new NodeId(parent.NodeId.IdentifierAsString + "/" + name, ns);
        }
        return new NodeId(name!, ns);
    }

    public override async ValueTask CreateAddressSpaceAsync(
        IDictionary<NodeId, IList<IReference>> externalReferences,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(externalReferences);
        NodeManagerBuilder builder = CreateFluentBuilder(NamespaceIndexes[0]);

        // Unparented, so the project folder is organized under Objects.
        INodeBuilder<FolderState> project = builder.AddFolder(_config.ProjectName);
        project.Node.Description = new LocalizedText("en", $"Project {_config.ProjectName}" + (_config.Server.WritesEnabled ? " (whitelisted writes for Operator users)" : " (read-only)"));
        NodeId projectId = project.Node.NodeId;

        foreach (MachineConfig m in _config.Machines)
        {
            INodeBuilder<BaseObjectState> machine = builder.AddObject(m.Name, projectId);
            machine.Node.Description = new LocalizedText("en", CommsPath.IsRsLinx(m.Comms) ? $"MicroLogix through RSLinx Classic topic [{m.RsLinxTopic}]" : $"MicroLogix at {m.PlcIp}:{m.Port}");
            NodeId machineId = machine.Node.NodeId;

            NodeId diagId = builder.AddObject(DiagnosticsName, machineId).Node.NodeId;
            var mn = new MachineNodes
            {
                State = AddVar<string>(builder, diagId, "State", "Starting, Connected, Disconnected or Disabled.", Variant.From(m.Enabled ? "Starting" : "Disabled"), m.PollIntervalMs),
                Connected = AddVar<bool>(builder, diagId, "Connected", "True while the last poll read at least one tag.", Variant.From(false), m.PollIntervalMs),
                LastError = AddVar<string>(builder, diagId, "LastError", "Last read error text from libplctag.", Variant.From(""), m.PollIntervalMs),
                LastGoodReadUtc = AddVar<DateTime>(builder, diagId, "LastGoodReadUtc", "UTC time of the last poll with at least one Good read.", Variant.From(DateTime.MinValue), m.PollIntervalMs),
                LastPollMs = AddVar<double>(builder, diagId, "LastPollMs", "Duration of the last poll cycle in ms.", Variant.From(0.0), m.PollIntervalMs),
                ConsecutiveFailures = AddVar<int>(builder, diagId, "ConsecutiveFailures", "Failed polls in a row.", Variant.From(0), m.PollIntervalMs),
                PlcEndpoint = AddVar<string>(builder, diagId, "PlcEndpoint", "PLC IP:port from the config.", Variant.From(CommsPath.IsRsLinx(m.Comms) ? $"RSLinx [{m.RsLinxTopic}]" : $"{m.PlcIp}:{m.Port}"), m.PollIntervalMs),
            };
            _machineNodes[m.Name] = mn;

            var topicFolders = new Dictionary<string, NodeId>(StringComparer.OrdinalIgnoreCase);
            foreach (TagConfig t in m.Tags)
            {
                NodeId parentId = machineId;
                if (t.Topic is not null)
                {
                    if (!topicFolders.TryGetValue(t.Topic, out parentId))
                    {
                        INodeBuilder<BaseObjectState> folder = builder.AddObject(t.Topic, machineId);
                        folder.Node.Description = new LocalizedText("en", $"Topic {t.Topic} on {m.Name}");
                        parentId = folder.Node.NodeId;
                        topicFolders[t.Topic] = parentId;
                    }
                }
                string desc = $"{t.Address} {t.DataType}{(t.DataType == TagDataType.INT16_ARRAY ? " x" + t.Count : "")}. {t.Description}".Trim();
                BaseVariableState v = t.DataType switch
                {
                    TagDataType.INT16 => AddVar<short>(builder, parentId, t.BrowseName, desc, Variant.Null, m.PollIntervalMs),
                    TagDataType.FLOAT32 => AddVar<float>(builder, parentId, t.BrowseName, desc, Variant.Null, m.PollIntervalMs),
                    TagDataType.BOOL => AddVar<bool>(builder, parentId, t.BrowseName, desc, Variant.Null, m.PollIntervalMs),
                    TagDataType.INT16_ARRAY => AddVar<ArrayOf<short>>(builder, parentId, t.BrowseName, desc, Variant.Null, m.PollIntervalMs),
                    _ => throw new NotSupportedException(t.DataType.ToString()),
                };
                if (t.DataType == TagDataType.INT16_ARRAY)
                {
                    v.ArrayDimensions = [(uint)t.Count];
                }
                v.StatusCode = StatusCodes.BadWaitingForInitialData;
                _tagNodes[(m.Name, t.NodeKey)] = v;
                if (_config.Server.WritesEnabled && t.Writable && WritePolicy.CheckServerWritable(t) is null)
                {
                    MakeWritable(v, m, t);
                }
            }
        }

        await RegisterAuthoredNodesAsync(builder, cancellationToken).ConfigureAwait(false);
        await CompleteConfigureAsync(externalReferences, cancellationToken).ConfigureAwait(false);
        await SealConfigurationAsync(builder, cancellationToken).ConfigureAwait(false);

        StartPollers();
    }

    /// <summary>Adds a read-only variable. AccessLevel and UserAccessLevel are CurrentRead only.</summary>
    private static BaseVariableState AddVar<T>(
        INodeManagerBuilder builder, NodeId parent, string name, string description, Variant initial, int samplingMs)
    {
        IVariableBuilder<T> vb = builder.AddVariable<T>(name, parent);
        BaseVariableState node = vb.Node;
        node.DisplayName = new LocalizedText("en", name);
        node.Description = new LocalizedText("en", description);
        // Read-only by default. MakeWritable opens whitelisted tags only.
        node.AccessLevel = AccessLevels.CurrentRead;
        node.UserAccessLevel = AccessLevels.CurrentRead;
        node.MinimumSamplingInterval = samplingMs;
        node.Historizing = false;
        node.Value = initial;
        node.StatusCode = StatusCodes.Good;
        node.Timestamp = DateTime.UtcNow;
        return node;
    }

    /// <summary>Opens one whitelisted tag to writes. Every write still runs the checks in WriteTagAsync.</summary>
    private void MakeWritable(BaseVariableState v, MachineConfig m, TagConfig t)
    {
        v.AccessLevel = AccessLevels.CurrentReadOrWrite;
        // UserAccessLevel stays CurrentReadOrWrite for every user on purpose, so a
        // write from an anonymous or non-Operator session reaches WriteTagAsync,
        // is refused there with BadUserAccessDenied and lands in the audit log.
        v.UserAccessLevel = AccessLevels.CurrentReadOrWrite;
        v.OnWriteValueAsync = (context, node, range, value, ct) => WriteTagAsync(context, m, t, node, range, value, ct);
        if (!_writeGates.ContainsKey(m.Name))
        {
            _writeGates[m.Name] = new SemaphoreSlim(1, 1);
        }
        _writableCount++;
    }

    private static IUserIdentity? IdentityOf(ISystemContext context)
    {
        if (context is ServerSystemContext sc)
        {
            return sc.OperationContext?.UserIdentity ?? sc.OperationContext?.Session?.EffectiveIdentity;
        }
        return null;
    }

    private static bool IsOperator(ISystemContext context)
    {
        IUserIdentity? id = IdentityOf(context);
        if (id is null || id.TokenType != UserTokenType.UserName)
        {
            return false;
        }
        foreach (NodeId role in id.GrantedRoleIds)
        {
            if (role == ObjectIds.WellKnownRole_Operator)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// The only OPC UA write path to the PLC. Order: master switch, whitelist,
    /// Operator role, value type and range, then under the machine's write gate:
    /// permissive B11:0/1 read, old value read, write (bits: native masked
    /// write 0xAB), read-back. Every attempt is audited.
    /// </summary>
    private async ValueTask<AttributeWriteResult> WriteTagAsync(
        ISystemContext context, MachineConfig m, TagConfig t, NodeState node, NumericRange range, Variant value, CancellationToken ct)
    {
        IUserIdentity? id = IdentityOf(context);
        var op = (context as ServerSystemContext)?.OperationContext;
        string user = id is null ? "(none)" : id.TokenType == UserTokenType.Anonymous ? "anonymous" : id.DisplayName ?? "(unnamed)";
        string session = op?.Session is ISession s ? $"{s.SessionName} {s.Id}" : "(no session)";
        string client = op?.Session?.ClientApplicationUri ?? "";
        string nodeName = node.NodeId.ToString();
        string requested = FormatValue(value);
        string oldText = "", readback = "";

        AttributeWriteResult Done(StatusCode code, string result, string detail)
        {
            _audit.Append(new WriteAuditEntry(DateTimeOffset.Now, user, session, client, nodeName, t.Address, oldText, requested, readback, result, detail));
            if (StatusCode.IsGood(code))
            {
                _log.LogInformation("WRITE OK {Node} {Address} {Old} -> {New} (read-back {Readback}) by {User}", nodeName, t.Address, oldText, requested, readback, user);
            }
            else
            {
                _log.LogWarning("WRITE REJECTED {Node} {Address} value {New} by {User}: {Result} {Detail}", nodeName, t.Address, requested, user, result, detail);
            }
            return new AttributeWriteResult(new ServiceResult(code, new LocalizedText("en", detail)));
        }

        if (!_config.Server.WritesEnabled)
        {
            return Done(StatusCodes.BadNotWritable, "BadNotWritable", "server.writesEnabled is false.");
        }
        if (WritePolicy.CheckServerWritable(t) is string notAllowed)
        {
            return Done(StatusCodes.BadNotWritable, "BadNotWritable", notAllowed);
        }
        if (!IsOperator(context))
        {
            return Done(StatusCodes.BadUserAccessDenied, "BadUserAccessDenied", "Writes need a user with the Operator role. Anonymous and other users are read-only.");
        }
        if (!range.IsNull)
        {
            return Done(StatusCodes.BadIndexRangeInvalid, "BadIndexRangeInvalid", "Index ranges are not supported for writes.");
        }

        object target;
        if (t.DataType == TagDataType.BOOL)
        {
            if (!value.TryGetValue(out bool b))
            {
                return Done(StatusCodes.BadTypeMismatch, "BadTypeMismatch", "Value must be a Boolean.");
            }
            target = b;
            requested = FormatObject(b);
        }
        else
        {
            if (!TryGetInteger(value, out long n))
            {
                return Done(StatusCodes.BadTypeMismatch, "BadTypeMismatch", "Value must be an integer (Int16).");
            }
            (int min, int max) = WritePolicy.Int16Range(t);
            if (n < min || n > max)
            {
                return Done(StatusCodes.BadOutOfRange, "BadOutOfRange", $"Value {n} is outside {min} to {max} for {t.Address}.");
            }
            target = (short)n;
            requested = FormatObject(target);
        }

        if (CommsPath.IsRsLinx(m.Comms))
        {
            return Done(StatusCodes.BadNotWritable, "BadNotWritable", "Machine " + m.Name + " is read through RSLinx Classic (OPC DA). This server does not write through RSLinx. Not written.");
        }
        if (!_pollerByMachine.TryGetValue(m.Name, out MachinePoller? poller))
        {
            return Done(StatusCodes.BadOutOfService, "BadOutOfService", $"Machine {m.Name} is disabled.");
        }
        SemaphoreSlim gate = _writeGates[m.Name];
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            TagReadResult perm = await poller.Reader.ReadAsync(WritePolicy.PermissiveTag, ct).ConfigureAwait(false);
            if (!perm.Ok)
            {
                return Done(StatusCodes.BadCommunicationError, "BadCommunicationError", $"Could not read permissive {WritePolicy.PermissiveAddress}: {perm.Status}. Not written.");
            }
            if (perm.Value is not true)
            {
                return Done(StatusCodes.BadInvalidState, "BadInvalidState", $"PLC permissive {WritePolicy.PermissiveAddress} is 0. Not written.");
            }
            TagReadResult before = await poller.Reader.ReadAsync(t, ct).ConfigureAwait(false);
            if (!before.Ok)
            {
                return Done(StatusCodes.BadCommunicationError, "BadCommunicationError", $"Read before write failed: {before.Status}. Not written.");
            }
            oldText = FormatObject(before.Value);
            try
            {
                if (target is bool bit)
                {
                    await MicroLogixWriter.WriteBitAsync(m, t, bit, BitWriteMethod.Native, ct).ConfigureAwait(false);
                }
                else
                {
                    await MicroLogixWriter.WriteInt16Async(m, t, (short)target, ct).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Done(StatusCodes.BadCommunicationError, "BadCommunicationError", "PLC write failed: " + ex.Message);
            }
            TagReadResult after = await poller.Reader.ReadAsync(t, ct).ConfigureAwait(false);
            readback = after.Ok ? FormatObject(after.Value) : "read failed: " + after.Status;
            if (after.Ok && Equals(after.Value, target))
            {
                return Done(StatusCodes.Good, "Good", "Written and read back.");
            }
            // The write was sent; the PLC (or its logic) shows a different value.
            return Done(StatusCodes.UncertainNoCommunicationLastUsableValue, "Uncertain", "Written, but the read-back does not match.");
        }
        finally
        {
            gate.Release();
        }
    }

    private static bool TryGetInteger(Variant v, out long n)
    {
        n = 0;
        if (v.TryGetValue(out short s)) { n = s; return true; }
        if (v.TryGetValue(out int i)) { n = i; return true; }
        if (v.TryGetValue(out ushort us)) { n = us; return true; }
        if (v.TryGetValue(out sbyte sb)) { n = sb; return true; }
        if (v.TryGetValue(out byte by)) { n = by; return true; }
        if (v.TryGetValue(out uint ui)) { n = ui; return true; }
        if (v.TryGetValue(out long l)) { n = l; return true; }
        return false;
    }

    private static string FormatValue(Variant v) => v.ToString() ?? "";

    private static string FormatObject(object? o) => o switch
    {
        null => "",
        bool b => b ? "1" : "0",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => o.ToString() ?? "",
    };

    private void StartPollers()
    {
        foreach (MachineConfig m in _config.Machines)
        {
            if (!m.Enabled)
            {
                OnMachineStatus(m, new MachineStatus(MachineState.Disabled, "Disabled in config.", null, 0, 0));
                continue;
            }
            var p = new MachinePoller(m, this, _loggers.CreateLogger("Studio500.Poller." + m.Name));
            _pollers.Add(p);
            _pollerByMachine[m.Name] = p;
            p.Start();
        }
        _log.LogInformation("Address space ready: project {Project}, {Machines} machines, {Tags} tags, {Writable} writable (Operator only, whitelist {Whitelist}, permissive {Permissive}).",
            _config.ProjectName, _config.Machines.Count, _tagNodes.Count, _writableCount,
            string.Join(" ", WritePolicy.HardWhitelist.Select(w => w.Address)), WritePolicy.PermissiveAddress);
    }

    public void OnTagResult(MachineConfig machine, TagConfig tag, TagReadResult result)
    {
        if (!_tagNodes.TryGetValue((machine.Name, tag.NodeKey), out BaseVariableState? node))
        {
            return;
        }
        lock (_updateLock)
        {
            if (result.Ok)
            {
                node.Value = result.Value switch
                {
                    short s => Variant.From(s),
                    float f => Variant.From(f),
                    bool b => Variant.From(b),
                    short[] a => Variant.From((ArrayOf<short>)a),
                    _ => Variant.Null,
                };
                node.StatusCode = StatusCodes.Good;
            }
            else
            {
                node.Value = Variant.Null;
                node.StatusCode = StatusCodes.BadCommunicationError;
            }
            node.Timestamp = result.SourceTimestampUtc;
            node.ClearChangeMasks(SystemContext, includeChildren: false);
        }
    }

    public void OnMachineStatus(MachineConfig machine, MachineStatus status)
    {
        if (!_machineNodes.TryGetValue(machine.Name, out MachineNodes? mn))
        {
            return;
        }
        DateTime now = DateTime.UtcNow;
        lock (_updateLock)
        {
            Set(mn.State, Variant.From(status.State.ToString()), now);
            Set(mn.Connected, Variant.From(status.State == MachineState.Connected), now);
            Set(mn.LastError, Variant.From(status.LastError ?? ""), now);
            if (status.LastGoodReadUtc is DateTime lg)
            {
                Set(mn.LastGoodReadUtc, Variant.From(lg), now);
            }
            Set(mn.LastPollMs, Variant.From(status.LastPollMs), now);
            Set(mn.ConsecutiveFailures, Variant.From(status.ConsecutiveFailures), now);

            if (status.State == MachineState.Disconnected)
            {
                // Comms failure: every tag on this machine goes Bad.
                foreach (TagConfig t in machine.Tags)
                {
                    if (_tagNodes.TryGetValue((machine.Name, t.NodeKey), out BaseVariableState? v) &&
                        v.StatusCode != StatusCodes.BadNoCommunication)
                    {
                        v.Value = Variant.Null;
                        v.StatusCode = StatusCodes.BadNoCommunication;
                        v.Timestamp = now;
                        v.ClearChangeMasks(SystemContext, includeChildren: false);
                    }
                }
            }
            else if (status.State == MachineState.Disabled)
            {
                foreach (TagConfig t in machine.Tags)
                {
                    if (_tagNodes.TryGetValue((machine.Name, t.NodeKey), out BaseVariableState? v))
                    {
                        v.StatusCode = StatusCodes.BadOutOfService;
                        v.Timestamp = now;
                        v.ClearChangeMasks(SystemContext, includeChildren: false);
                    }
                }
            }
        }
    }

    private void Set(BaseVariableState v, Variant value, DateTime ts)
    {
        v.Value = value;
        v.StatusCode = StatusCodes.Good;
        v.Timestamp = ts;
        v.ClearChangeMasks(SystemContext, includeChildren: false);
    }

    protected override async ValueTask DisposeAsyncCore()
    {
        foreach (MachinePoller p in _pollers)
        {
            await p.DisposeAsync().ConfigureAwait(false);
        }
        _pollers.Clear();
        _pollerByMachine.Clear();
        foreach (SemaphoreSlim g in _writeGates.Values)
        {
            g.Dispose();
        }
        _writeGates.Clear();
        await base.DisposeAsyncCore().ConfigureAwait(false);
    }
}
