// Copyright (c) Bartlow Enterprises. All rights reserved.
// Topics decide what OUTSIDE OPC UA clients can see. The Server can reach every address of a PLC;
// a Topic lists the addresses it publishes, and outside clients are read-only unless an item grants write.
//
// Rules, all in this file so the Server, the admin window and Verify use the same code:
//   1. A machine with at least one Topic publishes ONLY its Topic items (Objects/Project/Machine/Topic/Item).
//   2. A machine with no Topic publishes its machine tag map as before (Objects/Project/Machine/Tag). No config
//      written before Topics existed changes behavior.
//   3. Everything is read-only unless the item has write: true.
//   4. A write grant is only a request. The Server still applies server.writesEnabled, WritePolicy (code, not
//      config), the Operator role and the PLC permissive. A grant on an address the policy refuses does nothing.
using Studio500.Core.Plc;

namespace Studio500.Core.Config;

/// <summary>One address an outside client can see, with the tag the Server polls for it.</summary>
public sealed record PublishedItem(string Machine, string? Topic, TagConfig Tag, bool WriteGranted);

public static class TopicPolicy
{
    /// <summary>Longest Topic or item name (same rule as machine and tag names).</summary>
    public const int MaxNameLength = 64;

    /// <summary>Data type for an address: a bit or timer/counter status bit is BOOL, an F file is FLOAT32,
    /// several words is INT16_ARRAY, anything else INT16. Null when the address does not parse.</summary>
    public static TagDataType? InferType(string? address, int count = 1)
    {
        if (!PcccAddress.TryParse(address, out PcccAddress? a, out _) || a is null) return null;
        if (a.Bit is not null || (a.HasSubElement && a.IsSubElementBit)) return TagDataType.BOOL;
        if (a.FileType == "F") return TagDataType.FLOAT32;
        if (count > 1 && a.Bit is null && !a.HasSubElement) return TagDataType.INT16_ARRAY;
        return TagDataType.INT16;
    }

    /// <summary>The name outside clients see for an item: its Name, or the address made safe (N7:0 gives N7_0, B3:0/5 gives B3_0_5).</summary>
    public static string ItemName(TopicItem item)
    {
        if (!string.IsNullOrWhiteSpace(item.Name)) return item.Name.Trim();
        var chars = (item.Address ?? "").Trim().ToUpperInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_').ToArray();
        return new string(chars).Trim('_');
    }

    /// <summary>Topics of one machine, in file order.</summary>
    public static IEnumerable<TopicConfig> TopicsOf(ProjectConfig cfg, string machine) =>
        cfg.Topics.Where(t => string.Equals(t.Machine, machine, StringComparison.OrdinalIgnoreCase));

    /// <summary>True when the machine publishes Topic items (rule 1) instead of its tag map (rule 2).</summary>
    public static bool UsesTopics(ProjectConfig cfg, string machine) => TopicsOf(cfg, machine).Any();

    /// <summary>The tag the Server polls and publishes for a Topic item.</summary>
    public static TagConfig ToTag(TopicConfig topic, TopicItem item)
    {
        TagDataType type = InferType(item.Address, item.Count) ?? TagDataType.INT16;
        return new TagConfig
        {
            BrowseName = ItemName(item),
            Address = item.Address.Trim().ToUpperInvariant(),
            DataType = type,
            Count = type == TagDataType.INT16_ARRAY ? item.Count : 1,
            Description = item.Description,
            Writable = item.Write,
            MinValue = item.MinValue,
            MaxValue = item.MaxValue,
            Topic = topic.Name,
        };
    }

    /// <summary>What outside clients can see on one machine, by rules 1 to 3.</summary>
    public static IReadOnlyList<PublishedItem> Published(ProjectConfig cfg, MachineConfig machine)
    {
        var list = new List<PublishedItem>();
        if (!UsesTopics(cfg, machine.Name))
        {
            foreach (TagConfig t in machine.Tags) list.Add(new PublishedItem(machine.Name, null, t, t.Writable));
            return list;
        }
        foreach (TopicConfig topic in TopicsOf(cfg, machine.Name))
            foreach (TopicItem item in topic.Items)
            {
                TagConfig t = ToTag(topic, item);
                list.Add(new PublishedItem(machine.Name, topic.Name, t, item.Write));
            }
        return list;
    }

    /// <summary>
    /// A copy of the config where every machine's Tags are exactly what outside clients can see (rules 1 and 2).
    /// The Server builds its address space and its pollers from this copy. The file and the original object are not changed.
    /// </summary>
    public static ProjectConfig Publish(ProjectConfig cfg)
    {
        string json = System.Text.Json.JsonSerializer.Serialize(cfg, ConfigStore.JsonOptions);
        ProjectConfig copy = System.Text.Json.JsonSerializer.Deserialize<ProjectConfig>(json, ConfigStore.JsonOptions) ?? new ProjectConfig();
        foreach (MachineConfig m in copy.Machines)
            m.Tags = Published(copy, m).Select(p => p.Tag).ToList();
        return copy;
    }

    /// <summary>True when outside clients can see this address on this machine.</summary>
    public static bool IsVisible(ProjectConfig cfg, string machine, string address) =>
        Find(cfg, machine, address) is not null;

    /// <summary>True when an outside client may be offered a write on this address (the grant only; WritePolicy still applies).</summary>
    public static bool IsWriteGranted(ProjectConfig cfg, string machine, string address) =>
        Find(cfg, machine, address)?.WriteGranted == true;

    static PublishedItem? Find(ProjectConfig cfg, string machine, string address)
    {
        MachineConfig? m = cfg.Machines.FirstOrDefault(x => string.Equals(x.Name, machine, StringComparison.OrdinalIgnoreCase));
        if (m is null) return null;
        if (!PcccAddress.TryParse(address, out PcccAddress? want, out _)) return null;
        return Published(cfg, m).FirstOrDefault(p => PcccAddress.TryParse(p.Tag.Address, out PcccAddress? a, out _) && a == want);
    }

    /// <summary>
    /// Why a write grant on this address has no effect today, or null when the Server could accept it.
    /// Used by the admin window so the person sees it. Does not decide anything: the Server decides.
    /// </summary>
    public static string? WriteNote(string address, int count = 1)
    {
        TagDataType? type = InferType(address, count);
        if (type is null) return "The address is not valid.";
        var probe = new TagConfig { BrowseName = "probe", Address = address, DataType = type.Value, Count = count, Writable = true };
        if (MicroLogixWriter.CheckWritable(probe) is string notWritable) return notWritable;
        if (WritePolicy.CheckServerWritable(probe) is string refused) return refused;
        return null;
    }

    /// <summary>Problems in the Topics of a config (empty means valid). Called by ConfigStore.Validate.</summary>
    public static List<string> Validate(ProjectConfig cfg)
    {
        var errors = new List<string>();
        var topicNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (TopicConfig topic in cfg.Topics)
        {
            string where = $"topic '{topic.Name}'";
            if (!ConfigStore.IsSafeName(topic.Name))
                errors.Add($"{where}: name is required and may use letters, digits, '_', '-' and '.'.");
            else if (string.Equals(topic.Name, ConfigStore.ReservedMachineChildName, StringComparison.OrdinalIgnoreCase))
                errors.Add($"{where}: '{ConfigStore.ReservedMachineChildName}' is reserved for the per-machine status object.");
            else if (!topicNames.Add(topic.Machine + "/" + topic.Name))
                errors.Add($"{where}: duplicate topic name on machine '{topic.Machine}'.");
            if (!cfg.Machines.Any(m => string.Equals(m.Name, topic.Machine, StringComparison.OrdinalIgnoreCase)))
                errors.Add($"{where}: machine '{topic.Machine}' is not in the machines list.");
            var itemNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (TopicItem item in topic.Items)
            {
                string iw = $"{where}, address '{item.Address}'";
                if (!PcccAddress.TryParse(item.Address, out _, out string? perr))
                {
                    errors.Add($"{iw}: {perr}");
                    continue;
                }
                string name = ItemName(item);
                if (!ConfigStore.IsSafeName(name))
                    errors.Add($"{iw}: item name '{name}' is required and may use letters, digits, '_', '-' and '.'.");
                else if (!itemNames.Add(name))
                    errors.Add($"{iw}: duplicate item name '{name}' in this topic.");
                TagConfig tag = ToTag(topic, item);
                if (PcccAddress.ValidateTag(tag) is string terr) errors.Add($"{iw}: {terr}");
                else if (item.Write && MicroLogixWriter.CheckWritable(tag) is string werr) errors.Add($"{iw}: write grant not allowed: {werr}");
                if (item.MinValue is not null || item.MaxValue is not null)
                {
                    if (tag.DataType != TagDataType.INT16) errors.Add($"{iw}: minValue and maxValue apply to INT16 items only.");
                    int min = item.MinValue ?? short.MinValue, max = item.MaxValue ?? short.MaxValue;
                    if (min < short.MinValue || max > short.MaxValue || min > max)
                        errors.Add($"{iw}: minValue and maxValue must be within -32768 to 32767 and minValue <= maxValue.");
                }
            }
        }
        return errors;
    }
}
