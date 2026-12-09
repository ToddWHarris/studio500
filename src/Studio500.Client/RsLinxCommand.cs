// Copyright (c) Bartlow Enterprises. All rights reserved.
// "rslinx": read-only checks of the RSLinx Classic OPC DA comms path (Windows only). Never writes, never changes RSLinx.
//   (all subcommands accept --progid <ProgID>, default 'RSLinx OPC Server')
//   rslinx status [--live]            installed version/edition text, OPC ProgID registration; --live also connects (starts RSLinx Classic if needed)
//   rslinx topics                     topics from the RSLinx configuration (registry only, no OPC, no PLC traffic)
//   rslinx browse [a/b/c]             OPC address space of the RSLinx server (connects; reads no PLC data)
//   rslinx read <topic> <address>... --allow-ip <ip> [--source cache|device]
//                                     reads items [topic]address. The topic must exist in RSLinx. The PLC IP behind the topic must
//                                     be given with --allow-ip and match (so a read can never hit a PLC by mistake); the Exclude List still applies.
using Studio500.Core.Config;
using Studio500.Core.Plc;
using Studio500.Core.Plc.OpcDa;

static class RsLinxCommand
{
    public static async Task<int> RunAsync(string[] a, CancellationToken ct)
    {
        string sub = a.Length > 0 ? a[0] : "status";
        string progId = RsLinxConfig.DefaultProgId;
        for (int i = 0; i < a.Length - 1; i++) if (a[i] == "--progid") progId = a[i + 1];
        var conn = PlcReaders.Connector;
        var cfg = RsLinxConfig.Refresh();
        switch (sub)
        {
            case "status":
            {
                var s = a.Contains("--live") ? RsLinxAvailability.CheckLive(conn, cfg, progId) : RsLinxAvailability.CheckStatic(conn, cfg, progId);
                Console.WriteLine((s.Ok ? "OK: " : "NOT AVAILABLE: ") + s.Text);
                Console.WriteLine("Installed version: " + (cfg.InstalledVersion ?? "-") + "; edition text from registry: " + (cfg.InstallationVersionText ?? "-"));
                Console.WriteLine("Bitness: this process is " + (Environment.Is64BitProcess ? "64-bit" : "32-bit") + "; the RSLinx OPC server is 32-bit and is reached through the OPC proxy.");
                return s.Ok ? 0 : 2;
            }
            case "topics":
                if (cfg.Unavailable is string u) { Console.WriteLine(u); return 2; }
                foreach (var t in cfg.Topics) Console.WriteLine(t.Name + "\t" + (t.Driver.Length > 0 ? t.Driver : "-") + "\t" + (t.Ip ?? "-") + "\t" + t.HarmonyPath);
                Console.WriteLine(cfg.Topics.Count + " topic(s).");
                return 0;
            case "browse":
            {
                var path = a.Length > 1 && !a[1].StartsWith("--") ? a[1].Split('/', StringSplitOptions.RemoveEmptyEntries) : [];
                using var s = conn.Connect(progId);
                var st = s.GetStatus();
                Console.WriteLine("Server: " + st.StateText + " " + st.Vendor + " v" + st.Major + "." + st.Minor + "." + st.Build);
                try
                {
                    foreach (var b in s.BrowseBranches(path)) Console.WriteLine("branch\t" + b);
                    foreach (var l in s.BrowseLeaves(path, 100)) Console.WriteLine("leaf\t" + l);
                }
                catch (Exception ex) { Console.Error.WriteLine("Browse failed: " + ex.GetType().Name + " HRESULT 0x" + ex.HResult.ToString("X8") + ": " + ex.Message + "\n" + ex.StackTrace); return 3; }
                return 0;
            }
            case "read":
            {
                if (a.Length < 3) { Console.Error.WriteLine("rslinx read <topic> <address>... --allow-ip <ip>"); return 1; }
                string topic = a[1];
                string? allow = null; var src = OpcDaSource.Device; var addrs = new List<string>();
                for (int i = 2; i < a.Length; i++)
                {
                    if (a[i] == "--allow-ip" && i + 1 < a.Length) allow = a[++i];
                    else if (a[i] == "--source" && i + 1 < a.Length) src = a[++i] == "cache" ? OpcDaSource.Cache : OpcDaSource.Device;
                    else addrs.Add(a[i]);
                }
                var t = cfg.FindTopic(topic);
                if (t is null) { Console.Error.WriteLine("RSLinx has no topic '" + topic + "'. Not contacted."); return 2; }
                if (t.Ip is null) { Console.Error.WriteLine("Topic '" + t.Name + "' has no Ethernet IP in its RSLinx path. Not contacted."); return 2; }
                if (allow != t.Ip && !PlcWriteSwitch.IsLoopback(t.Ip)) { Console.Error.WriteLine("Topic '" + t.Name + "' points at " + t.Ip + ". Give --allow-ip " + t.Ip + " to read it. Not contacted."); return 2; }
                using var r = new RsLinxOpcReader(t.Name, conn, cfg, 2000, null, progId) { Source = src };
                if (r.Refused is string why) { Console.Error.WriteLine(why); return 2; }
                int bad = 0;
                foreach (var ad in addrs)
                {
                    var tag = new TagConfig { BrowseName = ad, Address = ad, DataType = ad.Contains('/') ? TagDataType.BOOL : ad.StartsWith("F", StringComparison.Ordinal) ? TagDataType.FLOAT32 : TagDataType.INT16 };
                    var res = await r.ReadAsync(tag, ct);
                    if (!res.Ok) bad++;
                    Console.WriteLine("[" + t.Name + "]" + ad + "\t" + (res.Ok ? "Good\t" + res.Value : "FAIL\t" + res.Status) + "\t" + res.ElapsedMs.ToString("0") + " ms");
                }
                return bad == 0 ? 0 : 3;
            }
            case "item-unknown":
            {
                // Diagnostic: AddItems + sync Read of item ids that must NOT exist (for example [NoSuchTopicXYZ]N7:0). Checks the interop error path
                // against a real server without reading any PLC. Refuses an id whose [name] is a configured RSLinx topic.
                var ids = a.Skip(1).Where(x => !x.StartsWith("--") && x != progId).ToList();
                foreach (var id in ids)
                    if (id.StartsWith("[") && id.IndexOf(']') > 1 && cfg.FindTopic(id[1..id.IndexOf(']')]) is not null)
                    { Console.Error.WriteLine(id + " names a configured RSLinx topic. This command is only for ids that do not exist."); return 2; }
                using var s = conn.Connect(progId);
                foreach (var v in s.Read(ids, OpcDaSource.Device))
                    Console.WriteLine(v.ItemId + "\tok=" + v.Ok + "\tHRESULT=0x" + ((uint)v.HResult).ToString("X8") + "\t" + v.Status);
                return 0;
            }
            default:
                Console.Error.WriteLine("rslinx status|topics|browse|read|item-unknown");
                return 1;
        }
    }
}
