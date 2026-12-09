using Studio500.View.Comms;

/// <summary>missing: 0.3.10 (#19, #20). The poller finds addresses the PLC does not have (a fake PLC that answers a PCCC
/// status error) without dropping the poll, retries them once a minute, and a transport error still fails the poll.
/// Where-used and descriptions for the TAGS NOT IN PLC list. #20: only bindable rows in the Address Browser (a .s5l).
/// No socket. Usage: Studio500.View.Tests missing [projectFolder]</summary>
static class MissingTests
{
    public static void Run(Action<bool, string> Check, string projectFolder)
    {
        var p = StationProject.Open(projectFolder);
        PollerSplit(Check, p);
        Uses(Check, p);
        Browser(Check);
    }

    static void PollerSplit(Action<bool, string> Check, StationProject p)
    {
        using var client = new PcccClient(new PlcEndpoint("test", "127.0.0.1", 44878));
        var poller = new Poller(client, p.Io, 500);
        var gone = new HashSet<(int File, int Elem)> { (7, 5), (7, 40) };
        bool slot2 = false;            // I:3 answers an address error until "downloaded"
        bool transport = false;
        var reads = new List<string>();
        var now = new DateTime(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);
        poller.UtcNow = () => now;
        poller.TestReader = (file, type, elem, sub, n) =>
        {
            if (transport) throw new CommsException("connection closed by peer");
            int eb = type == 0x8A ? 4 : type is 0x86 or 0x87 or 0x88 ? 6 : 2;
            int count = Math.Max(1, n / eb);
            lock (reads) reads.Add($"{file}:{type:X2}:{elem}x{count}");
            if (type == 0x83 && elem == 3 && !slot2) throw new PcccStatusException("PCCC STS 0x10 EXT 0x06");
            for (int e = elem; e < elem + count; e++) if (type != 0x83 && type != 0x82 && gone.Contains((file, e))) throw new PcccStatusException("PCCC STS 0xF0 EXT 0x06");
            var b = new byte[n];
            for (int i = 0; i < n / 2; i++) { var v = (short)((elem + i / Math.Max(1, eb / 2)) * 10 + i % Math.Max(1, eb / 2)); b[i * 2] = (byte)v; b[i * 2 + 1] = (byte)(v >> 8); }
            return b;
        };
        poller.Subscribe(["N7:0", "N7:4", "N7:5", "N7:6", "N7:40", "B3:0/2", "I:0.0/1", "I:3.0/0"]);
        poller.PollOnce();
        Check(poller.Missing.SequenceEqual(["I:3.0/0", "N7:40", "N7:5"]), "N7:5, N7:40 and I:3.0/0 are NotInPlc: " + string.Join(", ", poller.Missing));
        Check(poller.TryGet("N7:4", out var v4) && v4 is short s4 && s4 == 40 && poller.TryGet("N7:6", out var v6) && v6 is short s6 && s6 == 60 && poller.TryGet("N7:0", out _),
            "the rest of the block still reads (N7:0, N7:4 = 40, N7:6 = 60)");
        Check(poller.TryGet("B3:0/2", out _) && poller.TryGet("I:0.0/1", out _), "other files and I/O words still read");
        Check(!poller.TryGet("N7:5", out _) && poller.IsMissing("N7:5") && poller.IsMissing("n7:5") && poller.MissingCount == 3, "a missing address has no value (no stale data)");
        Check(reads.Any(r => r.StartsWith("7:89:0x")) && reads.Contains("7:89:5x1") && reads.Contains("7:89:4x1"), "a status error on the block read splits it into element reads: " + string.Join(" ", reads.Where(r => r.StartsWith("7:"))));
        reads.Clear();
        poller.PollOnce();
        Check(!reads.Any(r => r.Contains(":5x1")) && !reads.Any(r => r.StartsWith("7:89:40")) && !reads.Any(r => r.StartsWith("1:83:3")), "the next poll leaves the missing addresses out: " + string.Join(" ", reads));
        Check(reads.Where(r => r.StartsWith("7:89:")).SequenceEqual(["7:89:0x5", "7:89:6x1"]), "N7:0 and N7:4 in one block, N7:6 alone (not across N7:5): " + string.Join(" ", reads.Where(r => r.StartsWith("7:"))));
        gone.Remove((7, 5)); slot2 = true;
        now = now.AddSeconds(59); reads.Clear(); poller.PollOnce();
        Check(poller.IsMissing("N7:5") && !reads.Any(r => r.Contains(":5x1")), "59 s later: not tried yet");
        now = now.AddSeconds(2); poller.PollOnce();
        Check(!poller.IsMissing("N7:5") && poller.TryGet("N7:5", out var v5) && v5 is short s5 && s5 == 50 && !poller.IsMissing("I:3.0/0"), "after 60 s they are tried again: N7:5 = 50 and I:3.0/0 are back (program downloaded again): " + string.Join(", ", poller.Missing) + " " + string.Join(" ", reads));
        Check(poller.Missing.SequenceEqual(["N7:40"]), "N7:40 is still missing");
        transport = true;
        bool threw = false;
        try { poller.PollOnce(); } catch (CommsException e) when (e is not PcccStatusException) { threw = true; }
        Check(threw, "a transport error still fails the whole poll (comms Bad), it is not taken as missing");
        Check(poller.Missing.SequenceEqual(["N7:40"]), "and marks nothing missing");
    }

    static void Uses(Action<bool, string> Check, StationProject p)
    {
        var ctx = new BindingContext(p);
        var w = PlcUses.Where(p, ctx, "N7:11");
        Check(w.Any(x => x.StartsWith("screen ")), "N7:11 (prompt word) is used on a screen: " + string.Join("; ", w.Take(3)));
        var ai = p.Alarms.First(a => Binding.LooksLikeAddress(a.Trigger));
        Check(PlcUses.Where(p, ctx, ai.Trigger).Contains("alarm " + ai.Id), $"alarm trigger {ai.Trigger} lists alarm {ai.Id}");
        Check(PlcUses.Where(p, ctx, "N7:10").Contains("screen select word"), "N7:10 lists the screen select word");
        var (name, desc) = PlcUses.Describe(p, "B3:0/2");
        Check(name.Length > 0 || desc.Length > 0, $"B3:0/2 has a name or description from tags.json ({name} / {desc})");
        var o = p.Screens.Values.SelectMany(s => s.Objects).First(x => (string?)x["type"] == "numeric" && x["tag"] is not null);
        var oa = PlcUses.ObjectAddresses(p, ctx, o);
        Check(oa.Count > 0, $"a numeric object reads its address ({string.Join(",", oa)})");
    }

    static void Browser(Action<bool, string> Check)
    {
        var s5l = Environment.GetEnvironmentVariable("STUDIO500_VIEW_TEST_S5L") ?? "";
        if (!File.Exists(s5l)) { Console.WriteLine("SKIP Address Browser rows: set STUDIO500_VIEW_TEST_S5L to a .s5l"); return; }
        var db = PlcLink.Load(s5l);
        Check(!PlcLinkOptions.ShowUnbindableRows && !PlcLinkOptions.ShowSpecialRows, "defaults: unbindable and documentation rows hidden (#20)");
        var all = db.Files.SelectMany(f => PlcProjectDb.Walk(f.Node)).Where(n => n.Kind != PlcNodeKind.File).ToList();
        var hidden = all.Where(n => !n.Browsable).ToList();
        Check(hidden.Count == 41 && hidden.All(n => !n.InDataTable), $"41 rows hidden, all documented in the .EAS only (no data table or I/O word): {hidden.Count}");
        Check(hidden.Any(n => n.Address == "O:1.0/0") && hidden.Any(n => n.Address == "I:2.0/0") && hidden.Any(n => n.Address == "S:66"), "for example O:1.0/0 CLIPS_INSERT, I:2.0/0 RH RAIL PRESENT, S:66");
        Check(!db.Search("CLIPS_INSERT").Any() && !db.Search("", documentedOnly: true).Any(n => !n.InDataTable), "search and Documented only never return them");
        Check(db.Find("O:1.0/0") is { NotPickableReason: not null }, "a typed hidden address is still refused with its reason");
        Check(db.Find("B3:0/2")!.Browsable && db.Find("T4:3")!.Browsable && db.Find("T4:3.PRE")!.Browsable && db.Find("T4:3/DN")!.Browsable && db.Find("S:1")!.Browsable, "B3:0/2, T4:3 (folder), T4:3.PRE, T4:3/DN and S:1 are listed");
        Check(db.Files.All(f => f.Node.Browsable), "every data file still has something to bind (" + string.Join(" ", db.Files.Select(f => f.Key)) + ")");
        Check(all.Where(n => n.Browsable && n.Children.Count == 0).All(n => n.NotPickableReason is null), "every listed value row can be picked");
    }
}
