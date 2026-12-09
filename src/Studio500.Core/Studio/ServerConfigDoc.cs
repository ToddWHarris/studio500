// Copyright (c) Bartlow Enterprises. All rights reserved.
// The Server's project config as one editable document, shared by the admin settings window (Server, Users, Topics) and
// Logic's PLC List window. Replaces the config editing that lived in Studio 500 Setup (retired Dec 2026).
// No window code here, so Verify can test every rule. Writes only the config file the person saves.
using Studio500.Core.Config;
using Studio500.Core.Plc;

namespace Studio500.Core.Studio;

public sealed class ServerConfigDoc
{
    public const string DefaultFileName = "setup.json";

    public ProjectConfig Config { get; private set; }
    public string? Path { get; private set; }
    string _clean = "";

    /// <summary>Raised after any edit made through this document.</summary>
    public event Action? Changed;

    ServerConfigDoc(ProjectConfig cfg, string? path) { Config = cfg; Path = path; MarkClean(); }

    public static ServerConfigDoc New(string projectName = "NewProject") =>
        new(new ProjectConfig { ProjectName = projectName }, null);

    public static ServerConfigDoc Load(string path) => new(ConfigStore.Load(path), System.IO.Path.GetFullPath(path));

    /// <summary>Env STUDIO500_SERVER_CONFIG, then the newest existing config in the recent list, then setup.json beside the connections file.</summary>
    public static string? FindDefaultPath(IEnumerable<RecentItem>? recent = null)
    {
        var env = Environment.GetEnvironmentVariable("STUDIO500_SERVER_CONFIG");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env)) return System.IO.Path.GetFullPath(env);
        foreach (RecentItem i in RecentStore.ModuleRecent(RecentKind.Setup, 10, recent))
            if (File.Exists(i.Path)) return i.Path;
        string beside = DefaultSavePath();
        return File.Exists(beside) ? beside : null;
    }

    /// <summary>Where a new config is saved first: setup.json beside the communications list.</summary>
    public static string DefaultSavePath()
    {
        string conn = PlcConnectionStore.ResolvePath();
        string dir = System.IO.Path.GetDirectoryName(conn) ?? ".";
        return System.IO.Path.Combine(dir, DefaultFileName);
    }

    public static ServerConfigDoc OpenDefaultOrNew()
    {
        string? p = FindDefaultPath();
        if (p is not null)
        {
            try { return Load(p); } catch { /* fall through to a blank document */ }
        }
        return New();
    }

    string Json() => System.Text.Json.JsonSerializer.Serialize(Config, ConfigStore.JsonOptions);
    public bool IsDirty => Json() != _clean;
    public void MarkClean() => _clean = Json();
    void Touch() => Changed?.Invoke();

    public List<string> Validate() => ConfigStore.Validate(Config);

    /// <summary>Saves to <paramref name="path"/> (or the current path, or the default). False with the reasons when the config is not valid.</summary>
    public bool Save(out List<string> errors, string? path = null)
    {
        errors = Validate();
        if (errors.Count > 0) return false;
        string target = path ?? Path ?? DefaultSavePath();
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(target)) ?? ".");
        ConfigStore.Save(Config, target);
        Path = System.IO.Path.GetFullPath(target);
        RecentStore.Record(Path, RecentKind.Setup);
        MarkClean();
        Touch();
        return true;
    }

    // ---------------- machines (the PLC list) ----------------

    public MachineConfig AddMachine(string? name = null, string ip = "127.0.0.1", int port = 44818)
    {
        string n = name ?? NextName("PLC", Config.Machines.Select(m => m.Name));
        var m = new MachineConfig { Name = n, PlcIp = ip, Port = port };
        Config.Machines.Add(m);
        Touch();
        return m;
    }

    /// <summary>Removes a machine and the Topics that read it. Returns how many Topics went with it.</summary>
    public int RemoveMachine(string name)
    {
        Config.Machines.RemoveAll(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));
        int topics = Config.Topics.RemoveAll(t => string.Equals(t.Machine, name, StringComparison.OrdinalIgnoreCase));
        Touch();
        return topics;
    }

    /// <summary>Renames a machine and moves its Topics with it.</summary>
    public void RenameMachine(MachineConfig m, string newName)
    {
        string old = m.Name;
        m.Name = newName;
        foreach (TopicConfig t in Config.Topics.Where(t => string.Equals(t.Machine, old, StringComparison.OrdinalIgnoreCase)))
            t.Machine = newName;
        Touch();
    }

    // ---------------- topics ----------------

    public TopicConfig AddTopic(string machine, string? name = null)
    {
        string n = name ?? NextName("Topic", Config.Topics.Where(t => string.Equals(t.Machine, machine, StringComparison.OrdinalIgnoreCase)).Select(t => t.Name));
        var t = new TopicConfig { Name = n, Machine = machine };
        Config.Topics.Add(t);
        Touch();
        return t;
    }

    public void RemoveTopic(TopicConfig t) { Config.Topics.Remove(t); Touch(); }

    /// <summary>Adds an address to a Topic. Returns null when added, otherwise the reason (nothing is added).</summary>
    public string? AddItem(TopicConfig topic, string address, string? name = null, int count = 1)
    {
        address = (address ?? "").Trim();
        if (!PcccAddress.TryParse(address, out PcccAddress? a, out string? err) || a is null) return err;
        var item = new TopicItem { Address = a.ToString(), Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim(), Count = Math.Max(1, count) };
        string n = TopicPolicy.ItemName(item);
        if (!ConfigStore.IsSafeName(n)) return $"The name '{n}' may use letters, digits, '_', '-' and '.' only.";
        if (topic.Items.Any(i => string.Equals(TopicPolicy.ItemName(i), n, StringComparison.OrdinalIgnoreCase)))
            return $"This Topic already has '{n}'.";
        TagDataType? type = TopicPolicy.InferType(item.Address, item.Count);
        if (type is null) return "The address is not valid.";
        if (PcccAddress.ValidateTag(TopicPolicy.ToTag(topic, item)) is string verr) return verr;
        topic.Items.Add(item);
        Touch();
        return null;
    }

    public void RemoveItem(TopicConfig topic, TopicItem item) { topic.Items.Remove(item); Touch(); }

    /// <summary>Grants or removes write on one item. Returns a reason when a grant is not allowed for this address (nothing changes).</summary>
    public string? SetWrite(TopicConfig topic, TopicItem item, bool write)
    {
        if (write)
        {
            var tag = TopicPolicy.ToTag(topic, item);
            tag.Writable = true; // the grant being asked for; CheckWritable then tests the address and type
            if (MicroLogixWriter.CheckWritable(tag) is string reason) return reason;
        }
        item.Write = write;
        Touch();
        return null;
    }

    static string NextName(string stem, IEnumerable<string> existing)
    {
        var used = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
        for (int i = 1; ; i++) { string n = stem + i; if (!used.Contains(n)) return n; }
    }
}
