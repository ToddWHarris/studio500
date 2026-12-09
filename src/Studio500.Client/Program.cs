// Copyright (c) Bartlow Enterprises. All rights reserved.
// Console UA client (browse, read, subscribe, ping, and write with a user
// login), direct read-only MicroLogix probe, and the whitelisted bench write
// (plc-write: writable N/B INT16 words and B-file bits, no OPC UA), and the
// read-only two-machine compare (compare, CompareCommand.cs), and the offline S5BIN v1 converter / checker
// (s5bin convert | info | verify, S5BinCommand.cs).
using Studio500.Core.Config;
using Studio500.Core.Plc;
using Studio500.Ua;
using Opc.Ua;

try
{
    if (args.Length > 0 && args[0] == "s5bin") return S5BinCommand.Run(args.Skip(1).ToArray());
    if (args.Length > 0 && args[0] == "rslinx") return await RsLinxCommand.RunAsync(args.Skip(1).ToArray(), CancellationToken.None);
    if (args.Length > 0 && args[0] == "station") return StationCommand.Run(args.Skip(1).ToArray());
    if (args.Length == 0 || args.Contains("--help")) { Help(); return 0; }
    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
    if (args[0] == "plc-probe") return await Probe(args.Skip(1).ToArray(), cts.Token) ? 0 : 2;
    if (args[0] == "plc-write") return await PlcWrite(args.Skip(1).ToArray(), cts.Token);
    if (args[0] == "compare") return await CompareCommand.RunAsync(args.Skip(1).ToArray(), cts.Token);

    // Endpoint precedes the command; options can follow the command arguments.
    if (args.Length < 2) throw new ArgumentException("Endpoint and command are required.");
    string endpoint = args[0], command = args[1];
    if (command == "endpoints")
    {
        // Discovery only, no session: the endpoint URLs exactly as the server advertises them.
        foreach (EndpointDescription ep in await UaReadClient.GetEndpointsAsync(endpoint, cts.Token))
        {
            Console.WriteLine($"{ep.EndpointUrl} | {ep.SecurityMode} | {ep.SecurityPolicyUri?.Split('#').Last()} | {ep.Server?.ApplicationUri}");
        }
        return 0;
    }
    string[] targets = args.Skip(2).TakeWhile(a => !a.StartsWith("--", StringComparison.Ordinal)).ToArray();
    bool trust = args.Contains("--trust-server"), insecure = args.Contains("--insecure");
    if (trust) Console.Error.WriteLine("WARNING: --trust-server accepts untrusted server certificates. Local bench test only.");
    if (insecure) Console.Error.WriteLine("WARNING: --insecure selects SecurityPolicy None. Server must explicitly allow it.");
    string pki = Option(args, "--pki") ?? Path.Combine(Environment.CurrentDirectory, "pki-client");
    IUserIdentity? identity = null;
    if (Option(args, "--user") is string userName)
    {
        // Password from STUDIO500_PASSWORD (scripts) or typed without echo. Never on the command line.
        string? envPw = Studio500.Core.LegacyNames.GetEnv("STUDIO500_PASSWORD");
        byte[] pw = !string.IsNullOrEmpty(envPw) ? System.Text.Encoding.UTF8.GetBytes(envPw)
            : ReadPasswordOrExit($"Password for {userName}: ");
        identity = new UserIdentity(userName, pw);
    }
    using var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
    connectTimeout.CancelAfter(TimeSpan.FromSeconds(30));
    await using var client = await UaReadClient.ConnectAsync(endpoint, trust, pki, connectTimeout.Token, insecure, identity);
    Console.Error.WriteLine("Session user: " + (identity is null ? "anonymous" : identity.DisplayName));
    switch (command)
    {
        case "ping":
            DataValue clock = await client.ReadAsync(VariableIds.Server_ServerStatus_CurrentTime, cts.Token);
            Console.WriteLine("UA server clock: " + UaReadClient.Format(clock));
            return StatusCode.IsBad(clock.StatusCode) ? 2 : 0;
        case "browse":
            await BrowseTree(client, targets.FirstOrDefault() ?? "Objects", cts.Token);
            break;
        case "read":
            if (targets.Length != 1) throw new ArgumentException("read requires one nodeId or path.");
            DataValue value = await client.ReadAsync(await client.ResolveAsync(targets[0], cts.Token), cts.Token);
            Console.WriteLine(targets[0] + " = " + UaReadClient.Format(value));
            return StatusCode.IsBad(value.StatusCode) ? 2 : 0;
        case "write":
        {
            if (targets.Length != 2) throw new ArgumentException("write requires a nodeId or path and a value.");
            NodeId node = await client.ResolveAsync(targets[0], cts.Token);
            DataValue current = await client.ReadAsync(node, cts.Token);
            Console.WriteLine($"[read before] {targets[0]} = {UaReadClient.Format(current)}");
            Variant v = ParseWriteValue(targets[1], current, Option(args, "--type"));
            StatusCode sc = await client.WriteAsync(node, v, cts.Token);
            Console.WriteLine($"[write] {targets[0]} <- {v} status={sc}");
            await Task.Delay(1500, cts.Token);
            DataValue after = await client.ReadAsync(node, cts.Token);
            Console.WriteLine($"[read after] {targets[0]} = {UaReadClient.Format(after)}");
            return StatusCode.IsGood(sc) ? 0 : 3;
        }
        case "subscribe":
            if (targets.Length == 0) throw new ArgumentException("subscribe requires one or more paths.");
            Console.WriteLine("DataChange stream. Ctrl+C to stop.");
            var tasks = new List<Task>();
            foreach (string path in targets)
            {
                NodeId node = await client.ResolveAsync(path, cts.Token);
                tasks.Add(client.SubscribeAsync(node, v => Console.WriteLine(path + " = " + UaReadClient.Format(v)), cts.Token));
            }
            await Task.WhenAll(tasks);
            break;
        default:
            throw new ArgumentException("Unknown command: " + command);
    }
    return 0;
}
catch (OperationCanceledException) { return 0; }
catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }

static async Task BrowseTree(UaReadClient c, string path, CancellationToken ct)
{
    NodeId root = await c.ResolveAsync(path, ct);
    var visited = new HashSet<NodeId>();
    async Task Walk(NodeId id, string prefix, int depth)
    {
        if (depth > 8 || !visited.Add(id)) return;
        foreach (ReferenceDescription child in await c.BrowseAsync(id, ct))
        {
            NodeId childId = ExpandedNodeId.ToNodeId(child.NodeId, c.Session.NamespaceUris);
            Console.WriteLine($"{prefix}{child.BrowseName.Name} [{child.NodeClass}] {childId}");
            // Skip recursion through the standard Server object by default.
            if (child.NodeClass == NodeClass.Object && childId.NamespaceIndex != 0)
                await Walk(childId, prefix + "  ", depth + 1);
        }
    }
    await Walk(root, "", 0);
}

static async Task<bool> Probe(string[] a, CancellationToken ct)
{
    if (!a.Contains("--confirm-read"))
        throw new ArgumentException("plc-probe contacts a PLC. After confirming the target and read scope, add --confirm-read.");
    var o = new ProbeOptions();
    string? config = Option(a, "--config");
    if (config != null)
    {
        ProjectConfig cfg = ConfigStore.Load(config);
        var errors = ConfigStore.Validate(cfg);
        if (errors.Count > 0) throw new ArgumentException(string.Join(Environment.NewLine, errors));
        string? name = Option(a, "--machine");
        MachineConfig m = cfg.Machines.SingleOrDefault(m => name == null || m.Name == name)
            ?? throw new ArgumentException("Use --machine to select exactly one machine from the config.");
        o.PlcIp = m.PlcIp; o.Port = m.Port; o.Path = m.Path; o.TimeoutMs = m.TimeoutMs;
        // A probe reads exactly the machine's configured tags, never silent examples.
        if (m.Tags.Count == 0) throw new ArgumentException($"Machine {m.Name} has no tags to read.");
        o.Tags = m.Tags.ToList();
        o.IntAddress = m.Tags.FirstOrDefault(t => t.DataType == TagDataType.INT16 && t.Address.StartsWith("N", StringComparison.OrdinalIgnoreCase))?.Address;
    }
    else
    {
        o.PlcIp = Option(a, "--ip") ?? throw new ArgumentException("--ip or --config is required.");
        o.IntAddress = Option(a, "--n") ?? throw new ArgumentException("--n <N address> is required.");
        o.FloatAddress = Option(a, "--f") ?? throw new ArgumentException("--f <F address> is required.");
        o.BitAddress = Option(a, "--b") ?? throw new ArgumentException("--b <B bit address> is required.");
        o.BlockAddress = Option(a, "--block") ?? throw new ArgumentException("--block <N address> is required.");
        o.Port = int.Parse(Option(a, "--port") ?? "44818");
        o.Path = Option(a, "--path");
        o.TimeoutMs = int.Parse(Option(a, "--timeout-ms") ?? "2000");
    }
    return await PlcProbe.RunAsync(o, Console.WriteLine, ct);
}

static async Task<int> PlcWrite(string[] a, CancellationToken ct)
{
    if (!a.Contains("--confirm-write"))
        throw new ArgumentException("plc-write changes a value in the PLC. After confirming the target, address and value, add --confirm-write.");
    string config = Option(a, "--config") ?? throw new ArgumentException("--config is required.");
    string machineName = Option(a, "--machine") ?? throw new ArgumentException("--machine is required.");
    string address = Option(a, "--address") ?? throw new ArgumentException("--address is required.");
    string valueText = Option(a, "--value") ?? throw new ArgumentException("--value is required.");
    BitWriteMethod method = (Option(a, "--bit-method") ?? "native").ToLowerInvariant() switch
    {
        "native" => BitWriteMethod.Native,
        "rmw" => BitWriteMethod.ReadModifyWrite,
        string other => throw new ArgumentException($"--bit-method must be native or rmw, not '{other}'."),
    };

    ProjectConfig cfg = ConfigStore.Load(config);
    var errors = ConfigStore.Validate(cfg);
    if (errors.Count > 0) throw new ArgumentException(string.Join(Environment.NewLine, errors));
    MachineConfig m = cfg.Machines.SingleOrDefault(x => x.Name == machineName)
        ?? throw new ArgumentException($"Machine '{machineName}' is not in the config.");
    if (!PcccAddress.TryParse(address, out PcccAddress? want, out string? addrErr)) throw new ArgumentException(addrErr);
    var matches = m.Tags.Where(t => PcccAddress.TryParse(t.Address, out PcccAddress? x, out _) && x == want && t.DataType is TagDataType.INT16 or TagDataType.BOOL).ToList();
    if (matches.Count == 0) throw new ArgumentException($"No INT16 or BOOL tag with address {want} in machine {m.Name}.");
    if (matches.Count > 1) throw new ArgumentException($"More than one tag has address {want} in machine {m.Name}: {string.Join(", ", matches.Select(t => t.BrowseName))}.");
    TagConfig tag = matches[0];
    if (MicroLogixWriter.CheckWritable(tag) is string refuse) throw new ArgumentException("Write refused: " + refuse);

    object value;
    if (tag.DataType == TagDataType.BOOL)
    {
        value = valueText.Trim().ToLowerInvariant() switch
        {
            "1" or "true" => true,
            "0" or "false" => false,
            _ => throw new ArgumentException("--value for a BOOL tag must be 0, 1, true or false."),
        };
    }
    else
    {
        if (!short.TryParse(valueText, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out short s))
            throw new ArgumentException("--value for an INT16 tag must be a whole number from -32768 to 32767.");
        value = s;
    }
    if (tag.DataType == TagDataType.INT16 && a.Contains("--bit-method"))
        throw new ArgumentException("--bit-method applies to BOOL tags only.");

    string how = tag.DataType == TagDataType.BOOL ? $" (bit write: {(method == BitWriteMethod.Native ? "native masked write" : "read-modify-write, racy")})" : "";
    Console.WriteLine($"plc-write {m.Name} {m.PlcIp}:{m.Port} tag {tag.BrowseName} ({tag.Address} {tag.DataType}) value {value}{how}");
    using var reader = MicroLogixReader.For(m);
    TagReadResult before = await reader.ReadAsync(tag, ct);
    Console.WriteLine($"[read before] {tag.Address} = {before.Value} status={before.Status}");
    if (!before.Ok) { Console.WriteLine("Not writing: the read before the write failed."); return 2; }
    try
    {
        if (value is bool b) await MicroLogixWriter.WriteBitAsync(m, tag, b, method, ct);
        else await MicroLogixWriter.WriteInt16Async(m, tag, (short)value, ct);
        Console.WriteLine($"[write] {tag.Address} <- {value} status=Good");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[write] {tag.Address} <- {value} FAILED: {ex.Message}");
        return 2;
    }
    TagReadResult after = await reader.ReadAsync(tag, ct);
    Console.WriteLine($"[read after] {tag.Address} = {after.Value} status={after.Status}");
    bool ok = after.Ok && Equals(after.Value, value);
    Console.WriteLine(ok ? $"RESULT: {tag.Address} changed {before.Value} -> {after.Value}." : "RESULT: read-back does not match the written value.");
    return ok ? 0 : 2;
}

static Variant ParseWriteValue(string text, DataValue current, string? type)
{
    string t = (type ?? (current.WrappedValue.TryGetValue(out bool _) ? "bool" : current.WrappedValue.TryGetValue(out short _) ? "int16" : "")).ToLowerInvariant();
    switch (t)
    {
        case "bool":
            return text.Trim().ToLowerInvariant() switch
            {
                "1" or "true" => Variant.From(true),
                "0" or "false" => Variant.From(false),
                _ => throw new ArgumentException("Value for a Boolean node must be 0, 1, true or false."),
            };
        case "int16":
            if (!short.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out short s))
                throw new ArgumentException("Value for an Int16 node must be a whole number from -32768 to 32767.");
            return Variant.From(s);
        default:
            throw new ArgumentException("Cannot tell the node's type from its current value. Add --type bool or --type int16.");
    }
}

static string? Option(string[] a, string name)
{
    int i = Array.IndexOf(a, name);
    return i < 0 ? null : i + 1 < a.Length ? a[i + 1] : throw new ArgumentException("Missing value after " + name);
}

static void Help()
{
    Console.WriteLine("Studio500.Client");
    Console.WriteLine("  s5bin convert <legacy.s5l | NAME.sim.json | plaintext.s5s> [--out <file>] [--in-place] [--io-config <file>]");
    Console.WriteLine("  s5bin info <file> | s5bin verify <file>   (S5BIN v1 Studio 500 files; offline)");
    Console.WriteLine("  station list [root] | station plan <machine dir> | station start <machine dir> [--emulator <dll>] [--log <file>]   (Start Station, loopback 127.0.0.1:44838 only)");
    Console.WriteLine("  <endpoint> browse [Objects/Project/Machine] [--trust-server] [--pki <folder>]");
    Console.WriteLine("  <endpoint> read <nodeId|path> [--trust-server]");
    Console.WriteLine("  <endpoint> subscribe <path...> [--trust-server]");
    Console.WriteLine("  <endpoint> ping [--trust-server]");
    Console.WriteLine("  <endpoint> endpoints   (discovery only: endpoint URLs and security modes the server advertises)");
    Console.WriteLine("  <endpoint> write <nodeId|path> <value> --user <name> [--type bool|int16] [--trust-server]");
    Console.WriteLine("    Reads, writes through the OPC UA server, waits 1.5 s, reads again. Operator users only.");
    Console.WriteLine("  --user <name> logs in (any command). Password from STUDIO500_PASSWORD or typed (not echoed). Default anonymous.");
    Console.WriteLine("  plc-probe --config <file> --machine <name> --confirm-read   (reads every tag of that machine)");
    Console.WriteLine("  plc-probe --ip <IP> --n <Naddr> --f <Faddr> --b <Bbit> --block <Naddr> --confirm-read");
    Console.WriteLine("    Optional: --port <44818> --path <route> --timeout-ms <2000>");
    Console.WriteLine("  plc-write --config <file> --machine <name> --address <addr> --value <v> --confirm-write");
    Console.WriteLine("    Writes one value to a tag marked \"writable\": true. INT16 words in N or B files (N7:0, B10:0),");
    Console.WriteLine("    or BOOL bits in B files (B11:0/0) with --value 0, 1, true or false. Reads before and after.");
    Console.WriteLine("    Optional for bits: --bit-method native (default, libplctag masked write) or rmw (racy fallback).");
    Console.WriteLine("  compare --config <file> --left <machine> --right <machine> [--right-config <file>] [--out <csv>]");
    Console.WriteLine("          [--duration-s <N>] [--interval-ms <ms>] [--settle-ms <500>] [--ignore <tag or address,...>]");
    Console.WriteLine("          [--no-default-ignore] [--log-all] [--confirm-read]");
    Console.WriteLine("    READ-ONLY. Reads the same tags from two PLCs (for example bench and emulator) and logs differences to CSV:");
    Console.WriteLine("    timestamp_et,tag,address,left_machine,left_value,right_machine,right_value,match. A difference is re-read");
    Console.WriteLine("    after --settle-ms before it counts. Exit 0 = all matched, 2 = mismatch, read error or missing tag.");
    Console.WriteLine("    Timer .ACC/.TT/.DN are ignored by default (time base not decoded yet). Non-loopback PLCs need --confirm-read.");
    Console.WriteLine("--insecure opts into None for an isolated bench test. Default is Basic256Sha256 SignAndEncrypt.");
}

static byte[] ReadPasswordOrExit(string prompt)
{
    // No terminal and nothing on stdin: say so and exit 2 instead of an InvalidOperationException from Console.ReadKey.
    try { return Studio500.Core.Security.UserStore.ReadPasswordFromConsole(prompt); }
    catch (Studio500.Core.Security.PasswordInputException ex) { Console.Error.WriteLine(ex.Message); Environment.Exit(2); return Array.Empty<byte>(); }
}
