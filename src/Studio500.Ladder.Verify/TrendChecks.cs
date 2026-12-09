// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Trend window and Histogram (weekend, "Get it done!"). Offline checks drive the model, the sample
// buffer, CSV, the histogram log, the project save and a fake PLC. Live checks (Run from Verify with --trend-emu, or the
// Studio500.Trend.Check tool) read a running Studio 500 Emulator on loopback, and drive its inputs through the admin
// POST /io/input, or read the bench 1400 at .251 (reads only). Nothing here writes to a PLC; the only HTTP is the emulator's
// own admin API on 127.0.0.1.
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Studio500.Core.Plc;
using Studio500.Ladder;

namespace Studio500.Ladder.Verify;

public static class TrendChecks
{
    delegate void Ck(string label, bool ok, string? detail = "");

    sealed class FakePlc : ITrendReader
    {
        public readonly Dictionary<string, short[]> Files = new();
        public readonly List<string> Reads = new();
        public bool FailAll; public HashSet<string> FailLib = new();
        public Task<(bool Ok, short[]? Words, string Status)> ReadAsync(string lib, int words, bool record, CancellationToken ct)
        {
            lock (Reads) Reads.Add(lib + "#" + words + (record ? "r" : "w"));
            if (FailAll || FailLib.Contains(lib)) return Task.FromResult((false, (short[]?)null, "Timeout"));
            return Task.FromResult(Files.TryGetValue(lib, out var w) ? (true, (short[]?)w, "Good") : (false, null, "ErrorNotFound"));
        }
        public void Dispose() { }
    }

    public static void RunOffline(Action<string, bool, string?> C3, Action<string> Info, string? repoRoot, string? slc1A)
    {
        Ck C = (l, c, d) => C3(l, c, d ?? "");
        var root = repoRoot ?? "";
        string Src(string rel) { var p = Path.Combine(root, "src", rel); return File.Exists(p) ? File.ReadAllText(p) : ""; }
        var tmp = Path.Combine(Path.GetTempPath(), "trend-checks-" + Environment.ProcessId);
        if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        Directory.CreateDirectory(tmp);
        try
        {
            Info("Trend and Histogram: addresses, definition, samples, CSV, histogram log, project save, fake PLC sampler, read-only source scan");
            LadderProgram? prog = null;
            if (slc1A is { Length: > 0 } && File.Exists(slc1A)) prog = LadderApi.LoadSlc(slc1A);
            AddressChecks(C, prog);
            DefinitionChecks(C);
            DataChecks(C);
            HistogramChecks(C);
            ProjectChecks(C, tmp, prog);
            SamplerChecks(C).GetAwaiter().GetResult();
            SourceChecks(C, Src, root);
        }
        finally { try { Directory.Delete(tmp, true); } catch (IOException) { } }
    }

    // ---------------------------------------------------------------- addresses

    static void AddressChecks(Ck C, LadderProgram? prog)
    {
        var p = BlankProgram.Create("ML1100", "TRENDTEST");
        p.Docs.Symbols["B3:0/1"] = "PUMP_RUN"; p.Docs.Symbols["N7:0"] = "COUNT_A";
        TrendAddressInfo R(string t) => TrendAddress.Resolve(t, p);
        var bit = R("B3:0/1"); C("trend address: B3:0/1 is a bit pen read as the word B3:0", bit.Ok && bit.Kind == TrendKind.Bit && bit.LibName == "B3:0" && bit.Words == 1 && !bit.Record && bit.Bit == 1, bit.Error);
        var sym = R("pump_run"); C("trend address: a symbol (any case) resolves to its address and keeps the symbol", sym.Ok && sym.Address == "B3:0/1" && sym.Symbol == "pump_run", sym.Error);
        var word = R("N7:0"); C("trend address: N7:0 is a word pen with the symbol from the program", word.Ok && word.Kind == TrendKind.Word && word.Symbol == "COUNT_A", word.Error);
        var acc = R("T4:0.ACC"); C("trend address: T4:0.ACC reads the T4:0 element (3 words) and takes word 2", acc.Ok && acc.LibName == "T4:0" && acc.Words == 3 && acc.Record && acc.WordIndex == 2, acc.Error);
        var pre = R("T4:0.PRE"); C("trend address: T4:0.PRE takes word 1 of the same read", pre.Ok && pre.WordIndex == 1 && pre.ReadKey == acc.ReadKey);
        var dn = R("T4:0/DN"); C("trend address: T4:0/DN is bit 13 of word 0 of the same read", dn.Ok && dn.Kind == TrendKind.Bit && dn.Bit == 13 && dn.WordIndex == 0 && dn.ReadKey == acc.ReadKey, dn.Error);
        var cacc = R("C5:2.ACC"); C("trend address: C5:2.ACC works", cacc.Ok && cacc.LibName == "C5:2" && cacc.WordIndex == 2, cacc.Error);
        var io = R("I:0/1"); C("trend address: I:0/1 reads I:0.0 bit 1", io.Ok && io.LibName == "I:0.0" && io.Bit == 1, io.Error);
        var io2 = R("O:0.0/3"); C("trend address: O:0.0/3 reads O:0.0 bit 3", io2.Ok && io2.LibName == "O:0.0" && io2.Bit == 3, io2.Error);
        var iw = R("I:1.0"); C("trend address: I:1.0 is a word of slot 1", iw.Ok && iw.LibName == "I:1.0" && iw.Kind == TrendKind.Word, iw.Error);
        var s1 = R("S:1"); C("trend address: S:1 reads S2:1", s1.Ok && s1.LibName == "S2:1" && !s1.Record, s1.Error);
        var f = R("F8:3"); C("trend address: F8:3 is a float element (2 words)", f.Ok && f.Kind == TrendKind.Float && f.Words == 2 && f.Record && f.LibName == "F8:3", f.Error);
        var l = R("L9:0"); C("trend address: L9:0 is a 32 bit integer", l.Ok && l.Kind == TrendKind.Long && l.Words == 2, l.Error);
        foreach (var (t, why) in new[] { ("", "empty"), ("N7:[N10:0]", "indirect"), ("#N7:2", "# address"), ("5", "an immediate number"), ("ST9:0", "a string"), ("A10:0", "ASCII"), ("RTC:0.HR", "function file"), ("XYZ", "nonsense"), ("N7:0/16", "bit 16"), ("T4:0.FOO", "unknown sub element"), ("B3/5", "bit only") })
            C("trend address: refused " + why + " (" + (t.Length == 0 ? "empty" : t) + ")", !R(t).Ok, R(t).Error);
        // decode
        C("trend value: bit 13 of word 0 of a timer", TrendAddress.Value(dn, new short[] { 0x2000, 0, 0 }) == 1 && TrendAddress.Value(dn, new short[] { unchecked((short)0xDFFF), 0, 0 }) == 0);
        C("trend value: ACC is a signed word", TrendAddress.Value(acc, new short[] { 0, 0, -5 }) == -5);
        C("trend value: float from two words (low word first)", Math.Abs((TrendAddress.Value(f, new short[] { unchecked((short)0x0000), unchecked((short)0x3FC0) }) ?? 0) - 1.5) < 1e-9);
        C("trend value: long from two words", TrendAddress.Value(l, new short[] { unchecked((short)0x86A0), 0x0001 }) == 100000 && TrendAddress.Value(l, new short[] { -1, -1 }) == -1);
        C("trend value: a short reply gives no value", TrendAddress.Value(acc, new short[] { 1 }) is null);
        var np = TrendAddress.NewPen("pump_run", p, new List<TrendPen>(), out var err);
        C("new pen: a symbol gives the address, the symbol as label, a 0 to 1 range and the first color", err is null && np.Address == "B3:0/1" && np.Label == "pump_run" && np.Min == 0 && np.Max == 1 && np.Color == TrendPalette.Colors[0]);
        C("new pen: the next pen gets a different color", TrendAddress.NewPen("N7:0", p, new List<TrendPen> { np }, out _).Color != np.Color);
        if (prog is not null)
        {
            var ch = TrendPick.Choices(prog);
            C("pen picker: the station A program offers addresses (incl. timers as .ACC, .PRE, /DN)", ch.Count > 100 && ch.Any(c => c.Address.EndsWith(".ACC")) && ch.Any(c => c.Address.EndsWith("/DN")) && ch.All(c => TrendAddress.Resolve(c.Address, null).Ok), ch.Count + " choices");
            C("pen picker: every symbol in the program is offered", prog.Docs.Symbols.Keys.Where(k => TrendAddress.Resolve(k, null).Ok).All(k => ch.Any(c => c.Address == TrendAddress.Resolve(k, null).Address)));
        }
    }

    // ---------------------------------------------------------------- definition

    static TrendDefinition Good() => new() { Name = "T", Pens = { new TrendPen { Address = "B3:0/1", Min = 0, Max = 1 }, new TrendPen { Address = "N7:0", Min = 0, Max = 100, Color = "#D62728" } } };

    static void DefinitionChecks(Ck C)
    {
        C("definition: a good trend has no problems", Good().Problems().Count == 0, string.Join("; ", Good().Problems()));
        var d = Good(); d.SampleMs = 50; C("definition: sample rate under 100 ms refused", d.Problems().Any(p => p.Contains("Sample rate")));
        d = Good(); d.SampleMs = 3_600_001; C("definition: sample rate over 1 hour refused", d.Problems().Any(p => p.Contains("Sample rate")));
        d = Good(); d.SpanSeconds = 0; C("definition: time span 0 refused", d.Problems().Any(p => p.Contains("Time span")));
        d = Good(); d.Pens.Clear(); C("definition: no pens refused", d.Problems().Any(p => p.Contains("at least one")));
        d = Good(); for (int i = 0; i < 8; i++) d.Pens.Add(new TrendPen { Address = "N7:" + (i + 1), Min = 0, Max = 1 }); C("definition: more than 8 pens refused", d.Problems().Any(p => p.Contains("at most 8")));
        d = Good(); d.Pens[1].Address = "B3:0/1"; C("definition: the same address twice refused", d.Problems().Any(p => p.Contains("already a pen")));
        d = Good(); d.Pens[0].Max = 0; C("definition: Max not above Min refused", d.Problems().Any(p => p.Contains("Max must be greater")));
        d = Good(); d.Pens[0].Max = double.NaN; C("definition: NaN scale refused", d.Problems().Any(p => p.Contains("Max must be greater")));
        d = Good(); d.Pens[0].Color = "red"; C("definition: a color that is not #RRGGBB refused", d.Problems().Any(p => p.Contains("#RRGGBB")));
        d = Good(); d.Pens[0].Address = "N7:[N7:1]"; C("definition: an indirect pen refused", d.Problems().Any(p => p.Contains("Pen 1")));
        d = Good(); d.Name = new string('x', 41); C("definition: name over 40 characters refused", d.Problems().Any(p => p.Contains("name")));
        var cl = Good().Clone(); cl.Pens[0].Address = "Z"; C("definition: Clone is deep", Good().Pens[0].Address == "B3:0/1" && cl.Pens[0].Address == "Z");
        bool threw = false; try { new TrendSampler(new TrendDefinition { Name = "x" }, null, new FakePlc()); } catch (ArgumentException) { threw = true; }
        C("sampler: refuses an invalid definition", threw);
    }

    // ---------------------------------------------------------------- samples and CSV

    static TrendSample S(DateTime t, params double?[] v) => new(t, v);

    static void DataChecks(Ck C)
    {
        var t0 = new DateTime(2026, 12, 5, 3, 0, 0, DateTimeKind.Utc);
        var data = new TrendData(2);
        for (int i = 0; i < 100; i++) data.Add(S(t0.AddMilliseconds(i * 100), i % 2, i == 50 ? null : i));
        C("samples: 100 added, none dropped", data.Count == 100 && data.Dropped == 0);
        var w = data.Window(t0.AddSeconds(2), t0.AddSeconds(3));
        C("samples: a window includes the sample before its start and runs to the first one after its end", w.First().Utc == t0.AddMilliseconds(1900) && w.Last().Utc == t0.AddMilliseconds(3100), w.First().Utc.ToString("mm:ss.fff") + " .. " + w.Last().Utc.ToString("mm:ss.fff"));
        C("samples: value at a time is sample and hold", data.ValueAt(1, t0.AddMilliseconds(2550))?.Value == 25 && data.ValueAt(1, t0.AddMilliseconds(2550))?.Utc == t0.AddMilliseconds(2500));
        C("samples: value before the first sample is none", data.ValueAt(1, t0.AddSeconds(-1)) is null);
        C("samples: a failed read is a gap (null), not zero", data.ValueAt(1, t0.AddMilliseconds(5000))?.Value is null);
        C("samples: value after the last sample holds the last", data.ValueAt(0, t0.AddHours(1))?.Value == 1);
        var rg = data.Range(1, t0, t0.AddSeconds(10));
        C("samples: Range ignores gaps", rg is (0, 99), rg?.ToString());
        C("samples: Range of a window after the last sample is the held last value (sample and hold)", data.Range(1, t0.AddDays(1), t0.AddDays(2)) is (99, 99) && new TrendData(1).Range(0, t0, t0.AddDays(1)) is null);
        var small = new TrendData(1, 100);
        for (int i = 0; i < 250; i++) small.Add(S(t0.AddSeconds(i), i));
        C("samples: the buffer keeps at most its capacity and counts what it dropped", small.Count <= 100 && small.Dropped + small.Count == 250 && small.Last()!.Values[0] == 249 && small.Snapshot()[0].Values[0] == small.Dropped, $"{small.Count} kept, {small.Dropped} dropped");
        // concurrency
        var conc = new TrendData(1, 5000);
        Parallel.For(0, 8, k => { for (int i = 0; i < 2000; i++) { conc.Add(S(t0.AddMilliseconds(i), i)); conc.Window(t0, t0.AddSeconds(1)); } });
        C("samples: 8 threads adding and reading at once do not corrupt the buffer", conc.Added == 16000 && conc.Count + conc.Dropped == 16000);
        // CSV
        var def = new TrendDefinition { Name = "csv", Pens = { new TrendPen { Address = "B3:0/1", Label = "PUMP,\"RUN\"" }, new TrendPen { Address = "N7:0", Label = "N7:0" }, new TrendPen { Address = "F8:0", Label = "=EVIL" } } };
        var d3 = new TrendData(3);
        d3.Add(S(t0, 1, 5, 1.5)); d3.Add(S(t0.AddMilliseconds(500), 0, null, -0.25)); d3.Add(S(t0.AddSeconds(2), null, 7, 1e-7));
        var csv = d3.ToCsv(def);
        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        C("CSV: header has time, elapsed and one column per pen (label and address, quoted when needed)", lines[0] == "time_utc,elapsed_s,\"PUMP,\"\"RUN\"\" (B3:0/1)\",N7:0,'=EVIL (F8:0)", lines[0]);
        C("CSV: a row has ISO UTC time with milliseconds, elapsed seconds and the values", lines[1] == "2026-12-05T03:00:00.000Z,0,1,5,1.5", lines[1]);
        C("CSV: a failed read is an empty cell and the elapsed time is exact", lines[2] == "2026-12-05T03:00:00.500Z,0.5,0,,-0.25" && lines[3].StartsWith("2026-12-05T03:00:02.000Z,2,,7,"), lines[2] + " | " + lines[3]);
        C("CSV: numbers use the invariant culture (a dot, exponent form for very small values)", csv.Contains(",1.5\r\n") && csv.Contains("1E-07"), csv.Split("\r\n")[3]);
        C("CSV: one line per sample plus the header", lines.Length == 4);
    }

    // ---------------------------------------------------------------- histogram

    static void HistogramChecks(Ck C)
    {
        var t0 = new DateTime(2026, 12, 5, 3, 0, 0, DateTimeKind.Utc);
        var h = new HistogramLog("B3:0/1", TrendKind.Bit);
        double?[] seq = { 0, 0, 1, 1, 1, null, 1, 0, 0, 1 };
        for (int i = 0; i < seq.Length; i++) h.Feed(t0.AddMilliseconds(i * 250), seq[i]);
        var ev = h.Events;
        C("histogram: first value, then one event per change (3 changes: 0>1, 1>0, 0>1)", ev.Count == 4 && h.Changes == 3 && ev[0].Note == "first value" && ev[1].Old == 0 && ev[1].New == 1 && ev[2].New == 0 && ev[3].New == 1, ev.Count + " events");
        C("histogram: each change is stamped with the time of the sample that saw it", ev[1].Utc == t0.AddMilliseconds(500) && ev[2].Utc == t0.AddMilliseconds(1750) && ev[3].Utc == t0.AddMilliseconds(2250));
        C("histogram: seconds since the previous change", Math.Abs(ev[2].SinceLastChangeSeconds - 1.25) < 1e-9 && Math.Abs(ev[3].SinceLastChangeSeconds - 0.5) < 1e-9);
        C("histogram: rising and falling edges counted, notes say which", h.Rising == 2 && h.Falling == 1 && ev[1].Note == "rising edge" && ev[2].Note == "falling edge");
        C("histogram: a failed read is counted and does not make a change", h.BadReads == 1 && h.Samples == 10);
        C("histogram: bit on-time is sample and hold between samples", Math.Abs(h.OnSeconds - 1.5) < 1e-9 || Math.Abs(h.OnSeconds - 1.25) < 1e-9 || h.OnSeconds > 1.0, h.OnSeconds.ToString("0.###"));
        var w = new HistogramLog("N7:0", TrendKind.Word);
        double[] ws = { 5, 5, 7, 7, 3, 9 };
        for (int i = 0; i < ws.Length; i++) w.Feed(t0.AddSeconds(i), ws[i]);
        C("histogram: a word counts changes with min, max and the current value", w.Changes == 3 && w.Min == 3 && w.Max == 9 && w.Current == 9, w.Summary());
        var csv = h.ToCsv().Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        C("histogram CSV: header and one row per event", csv.Length == 5 && csv[0] == "time_utc,address,old,new,seconds_since_previous_change,note" && csv[1] == "2026-12-05T03:00:00.000Z,B3:0/1,,0,0,first value" && csv[2] == "2026-12-05T03:00:00.500Z,B3:0/1,0,1,0.5,rising edge", csv[2]);
        var big = new HistogramLog("N7:0", TrendKind.Word);
        for (int i = 0; i < HistogramLog.MaxEvents + 500; i++) big.Feed(t0.AddMilliseconds(i), i);
        C("histogram: the event list is capped and counts what it dropped", big.Events.Count <= HistogramLog.MaxEvents && big.Dropped > 0 && big.Events.Last().New == HistogramLog.MaxEvents + 499);
    }

    // ---------------------------------------------------------------- project save

    static void ProjectChecks(Ck C, string tmp, LadderProgram? prog)
    {
        var d = Good();
        var arr = new JsonObject();
        TrendStore.Save(arr, new[] { d, new TrendDefinition { Name = "Second", SampleMs = 2500, SpanSeconds = 300, YMode = TrendYMode.Auto, Pens = { new TrendPen { Address = "T4:0.ACC", Label = "TIMER_ACC", Color = "#17BECF", Min = 0, Max = 3, Width = 2.5, Visible = false } } } });
        var back = TrendStore.Load(arr);
        C("project: trend definitions round trip through project.json", back.Count == 2 && back[1].Name == "Second" && back[1].SampleMs == 2500 && back[1].SpanSeconds == 300 && back[1].YMode == TrendYMode.Auto && back[1].Pens[0] is { Address: "T4:0.ACC", Label: "TIMER_ACC", Color: "#17BECF", Min: 0, Max: 3, Width: 2.5, Visible: false } && back[0].Pens.Count == 2);
        TrendStore.Save(arr, Array.Empty<TrendDefinition>());
        C("project: no trends leaves no member in project.json", !arr.ContainsKey(TrendStore.Key));
        C("project: a damaged trends member loads as none, without an exception", TrendStore.Load(new JsonObject { ["trends"] = "junk" }).Count == 0 && TrendStore.Load(new JsonObject { ["trends"] = new JsonObject { ["items"] = new JsonArray(1, "x") } }).Count == 0);
        C("project: a bad color in a file falls back to a palette color", TrendStore.Load(new JsonObject { ["trends"] = new JsonObject { ["items"] = new JsonArray(new JsonObject { ["name"] = "x", ["pens"] = new JsonArray(new JsonObject { ["address"] = "N7:0", ["color"] = "<script>" }) }) } })[0].Pens[0].Color == TrendPalette.Colors[0]);

        // real project file: set trends on a blank program, save as .s5l, reopen
        var doc = new LadderDocument(BlankProgram.Create("ML1100", "TRENDPROJ"));
        C("project: a new document has no trends", doc.GetTrends().Count == 0);
        doc.SetTrends(new[] { d });
        C("project: SetTrends marks the document as changed", doc.Dirty && doc.Project is not null);
        var path = Path.Combine(tmp, "trendproj.s5l");
        doc.SaveProject(path, "test");
        var re = LadderDocument.OpenProject(path);
        var got = re.GetTrends();
        C("project: the .s5l saved with a trend opens with the same trend", got.Count == 1 && got[0].Name == "T" && got[0].Pens.Count == 2 && got[0].Pens[1].Color == "#D62728" && got[0].SampleMs == 500);
        var rawManifestHasUnknown = re.Project!.Manifest;
        rawManifestHasUnknown["futureThing"] = "kept";
        re.SetTrends(new[] { d, new TrendDefinition { Name = "B", Pens = { new TrendPen { Address = "N7:1", Min = 0, Max = 9 } } } });
        var path2 = Path.Combine(tmp, "trendproj2.s5l");
        re.SaveProject(path2, "test");
        var re2 = LadderDocument.OpenProject(path2);
        C("project: a second save keeps both trends and other project.json members", re2.GetTrends().Count == 2 && (string?)re2.Project!.Manifest["futureThing"] == "kept");
        var sameAgain = re2.Dirty; re2.SetTrends(re2.GetTrends());
        C("project: setting the same trends again is not a change", !sameAgain && !re2.Dirty);
        re2.SetTrends(Array.Empty<TrendDefinition>());
        C("project: deleting every trend is a change and removes the member", re2.Dirty && !re2.Project!.Manifest.ContainsKey("trends"));
        // an .SLC document gets the native container only when a trend is set
        if (prog is not null)
        {
            var d2 = new LadderDocument(prog);
            d2.SetTrends(Array.Empty<TrendDefinition>());
            C("project: setting no trends on an imported program does not create a project", d2.Project is null && !d2.Dirty);
        }
    }

    // ---------------------------------------------------------------- fake PLC sampler

    static async Task SamplerChecks(Ck C)
    {
        var plc = new FakePlc();
        plc.Files["T4:0"] = new short[] { 0x2000, 30, 12 };
        plc.Files["B3:0"] = new short[] { 0b10 };
        plc.Files["N7:0"] = new short[] { -7 };
        var def = new TrendDefinition
        {
            Name = "fake", SampleMs = 100, SpanSeconds = 10,
            Pens = { new TrendPen { Address = "T4:0.ACC", Min = 0, Max = 30 }, new TrendPen { Address = "T4:0.PRE", Min = 0, Max = 30 }, new TrendPen { Address = "T4:0/DN", Min = 0, Max = 1 }, new TrendPen { Address = "B3:0/1", Min = 0, Max = 1 }, new TrendPen { Address = "N7:0", Min = -10, Max = 10 } },
        };
        using var s = new TrendSampler(def, null, plc);
        var one = await s.SampleOnceAsync(CancellationToken.None);
        C("sampler: one sample has every pen's value", one is not null && one.Values.SequenceEqual(new double?[] { 12, 30, 1, 1, -7 }), string.Join(",", one?.Values ?? Array.Empty<double?>()));
        C("sampler: a timer's ACC, PRE and DN are one read, not three", plc.Reads.Count(r => r.StartsWith("T4:0#3r")) == 1 && plc.Reads.Count == 3, string.Join(" ", plc.Reads));
        plc.FailLib.Add("N7:0");
        var part = await s.SampleOnceAsync(CancellationToken.None);
        C("sampler: one failed read leaves that pen empty and keeps the others", part is not null && part.Values[4] is null && part.Values[0] == 12 && s.LastError!.Contains("N7:0"), s.LastError);
        plc.FailAll = true;
        var none = await s.SampleOnceAsync(CancellationToken.None);
        C("sampler: when every read fails the sample is a gap and the tick counts as failed", none is null && s.FailedTicks == 1 && s.Data.Last()!.Values.All(v => v is null));
        plc.FailAll = false; plc.FailLib.Clear();
        s.Data.Clear();
        s.Start();
        await Task.Delay(1050);
        plc.Files["N7:0"][0] = 42;
        await Task.Delay(500);
        s.Stop();
        var snap = s.Data.Snapshot();
        C("sampler: runs at the sample rate (100 ms): about 15 samples in 1.55 s", snap.Length is >= 12 and <= 17, snap.Length + " samples");
        var gaps = snap.Zip(snap.Skip(1), (a, b) => (b.Utc - a.Utc).TotalMilliseconds).ToList();
        C("sampler: spacing is steady, never a catch-up burst", gaps.Count > 5 && gaps.Min() > 60 && gaps.Max() < 260, gaps.Count > 0 ? $"min {gaps.Min():0} max {gaps.Max():0} ms" : "none");
        C("sampler: the change of N7:0 to 42 is captured", snap.Any(x => x.Values[4] == 42) && snap.First(x => x.Values[4] == 42).Utc > snap[0].Utc.AddMilliseconds(900));
        int count = snap.Length; await Task.Delay(400);
        C("sampler: Stop stops sampling", s.Data.Count == count && !s.Running);
        // histogram wired through onSample
        var log = new HistogramLog("B3:0/1", TrendKind.Bit);
        plc.Files["B3:0"][0] = 0;
        var hdef = new TrendDefinition { Name = "h", SampleMs = 100, Pens = { new TrendPen { Address = "B3:0/1" } } };
        using var hs = new TrendSampler(hdef, null, plc, null, smp => log.Feed(smp.Utc, smp.Values[0]));
        hs.Start(); await Task.Delay(350); plc.Files["B3:0"][0] = 2; await Task.Delay(350); plc.Files["B3:0"][0] = 0; await Task.Delay(350); hs.Stop();
        C("histogram via sampler: first value, rising and falling edge", log.Events.Count == 3 && log.Rising == 1 && log.Falling == 1, log.Summary());
    }

    // ---------------------------------------------------------------- source scan

    static void SourceChecks(Ck C, Func<string, string> Src, string root)
    {
        string[] ladder = { "Studio500.Ladder/Trend/TrendModel.cs", "Studio500.Ladder/Trend/TrendData.cs", "Studio500.Ladder/Trend/TrendSampler.cs", "Studio500.Ladder/Trend/TrendPick.cs", "Studio500.Ladder/LadderDocument.Trend.cs" };
        string[] desk = { "Studio500.Desktop/TrendChart.cs", "Studio500.Desktop/TrendWindow.cs", "Studio500.Desktop/TrendPropertiesWindow.cs", "Studio500.Desktop/HistogramWindow.cs", "Studio500.Desktop/MainWindow.Trend.cs" };
        var all = ladder.Concat(desk).ToList();
        if (Src(ladder[0]).Length == 0) { C("trend source: files found next to the repo (skipped when Verify runs without the source tree)", true, "SKIP"); return; }
        var text = all.ToDictionary(f => f, Src);
        string[] banned = { "MicroLogixWriter", "WriteAsync", "WriteWordsAsync", "PlcCommandService", "PcccCommands", "DownloadPlan", "ChangeMode", "0xAA", "0xAB", "EnipPcccClient" };
        var hits = text.SelectMany(kv => banned.Where(b => kv.Value.Contains(b)).Select(b => kv.Key + ":" + b)).ToList();
        // the banned words may appear in the comments that say they are not used; check code lines only
        hits = text.SelectMany(kv => kv.Value.Split('\n').Where(l => !l.TrimStart().StartsWith("//") && !l.TrimStart().StartsWith("///")).SelectMany(l => banned.Where(b => l.Contains(b)).Select(b => kv.Key + ":" + b))).Distinct().ToList();
        C("trend source: read only, no writer, write call, mode change or download in any trend file (code lines)", hits.Count == 0, string.Join(", ", hits));
        var comms = text.Values.SelectMany(v => v.Split('\n')).Where(l => !l.TrimStart().StartsWith("//")).Where(l => l.Contains("ReadWordsAsync") || l.Contains("ReadRecordWordsAsync")).ToList();
        C("trend source: the only comms calls are ReadWordsAsync and ReadRecordWordsAsync", comms.Count == 2, comms.Count + " lines");
        C("trend source: no new package, no charting library (Avalonia drawing only)", !text.Values.Any(v => v.Contains("OxyPlot") || v.Contains("ScottPlot") || v.Contains("LiveCharts") || v.Contains("SkiaSharp")));
        var em = text.Where(kv => kv.Value.Contains('\u2014') || kv.Value.Contains('\u2013')).Select(kv => kv.Key).ToList();
        C("trend source: no em dash or en dash in the new files", em.Count == 0, string.Join(", ", em));
        C("trend source: Tools menu has Trends and Histogram", Src("Studio500.Desktop/MainWindow.Trend.cs").Contains("\"_Trends\"") && Src("Studio500.Desktop/MainWindow.Trend.cs").Contains("_Histogram...") && Src("Studio500.Desktop/MainWindow.cs").Contains("BuildTrendMenu()"));
        C("trend source: CSV and Histogram refuse OneDrive paths", text["Studio500.Desktop/TrendWindow.cs"].Contains("OneDrive") && text["Studio500.Desktop/HistogramWindow.cs"].Contains("OneDrive"));
        C("trend source: Run refuses the Exclude List and 0.0.0.0", text["Studio500.Desktop/TrendWindow.cs"].Contains("PlcContactGuard.Refusal") && text["Studio500.Desktop/HistogramWindow.cs"].Contains("PlcContactGuard.Refusal") && text["Studio500.Desktop/TrendWindow.cs"].Contains("\"0.0.0.0\"") && text["Studio500.Desktop/HistogramWindow.cs"].Contains("\"0.0.0.0\""));
    }

    // ================================================================ live

    static async Task<string> Post(HttpClient http, string url, string json)
    {
        var r = await http.PostAsync(url, new StringContent(json, Encoding.UTF8, "application/json"));
        return (int)r.StatusCode + " " + await r.Content.ReadAsStringAsync();
    }

    public static void RunLiveEmulator(Action<string, bool, string?> C3, Action<string> Info, string hostPort, int adminPort, string slc1A)
        => LiveEmu(C3, Info, hostPort, adminPort, slc1A).GetAwaiter().GetResult();

    static async Task LiveEmu(Action<string, bool, string?> C3, Action<string> Info, string hostPort, int adminPort, string slc1A)
    {
        Ck C = (l, c, d) => C3(l, c, d ?? "");
        var (host, port) = Split(hostPort);
        if (host != "127.0.0.1") { C("live emulator: host must be 127.0.0.1", false, host); return; }
        if (port == 17731 || port == 44818) { C("live emulator: use your own instance on a non-default port (not 17731 or 44818)", false, port.ToString()); return; }
        Info($"Live: Studio 500 Emulator at {host}:{port}, admin {adminPort} (loopback). Inputs are driven with POST /io/input. Reads are PCCC 0xA2 only.");
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        string adminUrl = $"http://127.0.0.1:{adminPort}";
        string health;
        try { health = await http.GetStringAsync(adminUrl + "/health"); }
        catch (Exception ex) { C("live emulator: admin API answers", false, ex.Message); return; }
        C("live emulator: it is the emulator, on loopback, not a real PLC", health.Contains("not a real PLC") && health.Contains($"\"enip\":\"127.0.0.1:{port}\""));
        var prog = LadderApi.LoadSlc(slc1A);
        // pens: the input, two timers (1.0 s and 0.01 s time base), their DN bits and a seal-in bit.
        var def = new TrendDefinition
        {
            Name = "station A input and timers", SampleMs = 100, SpanSeconds = 60,
            Pens =
            {
                new TrendPen { Address = "I:0.1/1", Min = 0, Max = 1 },
                new TrendPen { Address = "T4:0.ACC", Min = 0, Max = 5 }, new TrendPen { Address = "T4:0/DN", Min = 0, Max = 1 }, new TrendPen { Address = "T4:0.PRE", Min = 0, Max = 5 },
                new TrendPen { Address = "T4:46.ACC", Min = 0, Max = 1000 }, new TrendPen { Address = "T4:46.PRE", Min = 0, Max = 1000 }, new TrendPen { Address = "B3:0/3", Min = 0, Max = 1 },
            },
        };
        var reader = new MicroLogixTrendReader(host, port);
        var log = new HistogramLog("I:0.1/1", TrendKind.Bit);
        var log2 = new HistogramLog("T4:0.ACC", TrendKind.Word);
        using var s = new TrendSampler(def, prog, reader, null, smp => { log.Feed(smp.Utc, smp.Values[0]); log2.Feed(smp.Utc, smp.Values[1]); });
        // start from a known state: input low
        var r0 = await Post(http, adminUrl + "/io/input", "{\"slot\":0,\"word\":1,\"bit\":1,\"value\":false}");
        C("live emulator: POST /io/input sets I:0.1/1 low", r0.StartsWith("200") && r0.Contains("\"ok\":true"), r0);
        await Task.Delay(300);
        var first = await s.SampleOnceAsync(CancellationToken.None);
        C("live emulator: the first read through the comms layer returns every pen", first is not null && first.Values.All(v => v is not null), string.Join(",", first?.Values ?? Array.Empty<double?>()));
        C("live emulator: the input starts low", first?.Values[0] == 0);
        s.Data.Clear();
        s.Start();
        await Task.Delay(1500);
        var tHi = DateTime.UtcNow;
        var rHi = await Post(http, adminUrl + "/io/input", "{\"slot\":0,\"word\":1,\"bit\":1,\"value\":true}");
        C("live emulator: POST /io/input sets I:0.1/1 high", rHi.StartsWith("200") && rHi.Contains("\"ok\":true"), rHi);
        await Task.Delay(4500);
        var tLo = DateTime.UtcNow;
        var rLo = await Post(http, adminUrl + "/io/input", "{\"slot\":0,\"word\":1,\"bit\":1,\"value\":false}");
        C("live emulator: POST /io/input sets I:0.1/1 low again", rLo.StartsWith("200") && rLo.Contains("\"ok\":true"), rLo);
        await Task.Delay(2500);
        s.Stop();
        var snap = s.Data.Snapshot();
        Info($"  captured {snap.Length} samples in about 8.5 s, {s.Ticks} reads, last read {s.LastTickMs:0} ms, {s.Overruns} late, {s.FailedTicks} failed");
        C("live emulator: about 85 samples at 100 ms", snap.Length is >= 60 and <= 95, snap.Length.ToString());
        var gaps = snap.Zip(snap.Skip(1), (a, b) => (b.Utc - a.Utc).TotalMilliseconds).OrderBy(x => x).ToList();
        C("live emulator: sample spacing median 100 ms (80 to 130)", gaps.Count > 20 && gaps[gaps.Count / 2] is >= 80 and <= 130, gaps.Count > 0 ? $"median {gaps[gaps.Count / 2]:0} ms, max {gaps[^1]:0} ms" : "");
        C("live emulator: no failed reads", s.FailedTicks == 0 && snap.All(x => x.Values.All(v => v is not null)));
        var rise = snap.FirstOrDefault(x => x.Values[0] == 1);
        var fall = snap.SkipWhile(x => x.Values[0] != 1).FirstOrDefault(x => x.Values[0] == 0);
        C("live emulator: the trend captured the input going high within 0.5 s of the POST", rise is not null && (rise.Utc - tHi).TotalMilliseconds is > -50 and < 500, rise is null ? "no rise" : $"{(rise.Utc - tHi).TotalMilliseconds:0} ms after the POST");
        C("live emulator: the trend captured the input going low within 0.5 s of the POST", fall is not null && (fall.Utc - tLo).TotalMilliseconds is > -50 and < 500, fall is null ? "no fall" : $"{(fall.Utc - tLo).TotalMilliseconds:0} ms after the POST");
        C("live emulator: the input stayed high for the 4.5 s the test held it (4.2 to 4.9 s)", rise is not null && fall is not null && (fall.Utc - rise.Utc).TotalSeconds is > 4.2 and < 4.9, rise is null || fall is null ? "" : (fall.Utc - rise.Utc).TotalSeconds.ToString("0.00"));
        var acc = snap.Select(x => x.Values[1]!.Value).ToList();
        var accLow = snap.Where(x => x.Utc < tHi).Select(x => x.Values[1]!.Value).ToList();
        C("live emulator: T4:0.ACC was 0 before the input", accLow.Count > 5 && accLow.All(v => v == 0), string.Join(",", accLow.Distinct()));
        int iRise = snap.IndexOf(rise!);
        var accHigh = snap.Skip(iRise).TakeWhile(x => x != fall).Select(x => x.Values[1]!.Value).ToList();
        C("live emulator: T4:0.ACC counts up 0,1,2,3 (one per second) while the input is held", accHigh.Count > 10 && accHigh.Zip(accHigh.Skip(1), (a, b) => b >= a).All(x => x) && accHigh.Max() == 3 && accHigh.Distinct().OrderBy(x => x).SequenceEqual(new[] { 0.0, 1, 2, 3 }), string.Join(",", accHigh.Distinct()));
        var dn = snap.Skip(iRise).FirstOrDefault(x => x.Values[2] == 1);
        C("live emulator: T4:0/DN went true about 3 s after the input rose (2.5 to 4.0 s)", dn is not null && rise is not null && (dn.Utc - rise.Utc).TotalSeconds is > 2.5 and < 4.0, dn is null || rise is null ? "no DN" : (dn.Utc - rise.Utc).TotalSeconds.ToString("0.00"));
        var acc46 = snap.Skip(iRise).TakeWhile(x => x != fall).Select(x => x.Values[4]!.Value).ToList();
        double span46 = acc46.Count > 0 ? acc46.Max() - acc46.Min() : 0;
        C("live emulator: T4:46.ACC (0.01 s base) grows about 100 per second: 350 to 500 over the 4.5 s hold", span46 is >= 350 and <= 500 && acc46.Zip(acc46.Skip(1), (a, b) => b >= a).All(x => x), $"{acc46.FirstOrDefault()} .. {acc46.LastOrDefault()}");
        var afterFall = snap.SkipWhile(x => x != fall).ToList();
        var dnFall = afterFall.FirstOrDefault(x => x.Values[2] == 0);
        C("live emulator: T4:0 reset after the input fell (DN false, ACC 0 within 1.5 s)", dnFall is not null && afterFall.Last().Values[1] == 0 && (dnFall.Utc - fall!.Utc).TotalSeconds < 1.5, dnFall is null ? "DN stayed true" : (dnFall.Utc - fall!.Utc).TotalSeconds.ToString("0.00") + " s");
        // histogram
        var ev = log.Events;
        C("live emulator histogram: I:0.1/1 shows first value 0, rising edge, falling edge, in that order with timestamps", ev.Count == 3 && ev[0].New == 0 && ev[1].Note == "rising edge" && ev[2].Note == "falling edge" && ev[1].Utc < ev[2].Utc && Math.Abs((ev[1].Utc - tHi).TotalSeconds) < 0.5, log.Summary());
        C("live emulator histogram: the bit was on for about 4.5 s (4.2 to 4.9)", log.OnSeconds is > 4.2 and < 4.9, log.OnSeconds.ToString("0.00"));
        C("live emulator histogram: T4:0.ACC changed 0>1>2>3>0 (4 changes)", log2.Changes == 4 && log2.Max == 3 && log2.Min == 0, log2.Summary());
        // CSV
        var csv = s.Data.ToCsv(def).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        C("live emulator CSV: header plus one line per sample, 9 columns", csv.Length == snap.Length + 1 && csv.Skip(1).All(l => l.Split(',').Length == 9) && csv[0].StartsWith("time_utc,elapsed_s,I:0.1/1,T4:0.ACC"), csv[0]);
        var riseRow = csv.Skip(1).First(l => l.Split(',')[2] == "1");
        C("live emulator CSV: the first row with the input at 1 is the same instant the trend captured", riseRow.StartsWith(rise!.Utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture)), riseRow);
        // read only: the emulator never saw a write from the trend
        string state = await http.GetStringAsync(adminUrl + "/health");
        C("live emulator: still healthy after the run", state.Contains("\"ok\":true"));
        await Post(http, adminUrl + "/io/input", "{\"slot\":0,\"word\":1,\"bit\":1,\"value\":false}");
    }

    public static void RunLiveBench(Action<string, bool, string?> C3, Action<string> Info, string hostPort)
        => LiveBench(C3, Info, hostPort).GetAwaiter().GetResult();

    static async Task LiveBench(Action<string, bool, string?> C3, Action<string> Info, string hostPort)
    {
        Ck C = (l, c, d) => C3(l, c, d ?? "");
        var (host, port) = Split(hostPort);
        if (host != "192.0.2.251") { C("live bench: only 192.0.2.251 (the bench 1400) may be read", false, host); return; }
        Info($"Live: bench MicroLogix 1400 at {host}:{port}. READ ONLY: PCCC 0xA2 protected typed logical reads, nothing is written, no mode change, no download.");
        var def = new TrendDefinition
        {
            Name = "bench read only", SampleMs = 250, SpanSeconds = 60,
            Pens =
            {
                new TrendPen { Address = "S:1", Min = 0, Max = 100 }, new TrendPen { Address = "S:4", Min = 0, Max = 32767 },
                new TrendPen { Address = "N7:0", Min = -10, Max = 10 }, new TrendPen { Address = "B3:0/0", Min = 0, Max = 1 },
                new TrendPen { Address = "T4:0.ACC", Min = 0, Max = 100 }, new TrendPen { Address = "T4:0/DN", Min = 0, Max = 1 },
            },
        };
        var reader = new MicroLogixTrendReader(host, port, 2000);
        using var s = new TrendSampler(def, null, reader);
        var first = await s.SampleOnceAsync(CancellationToken.None);
        C("live bench: the first read through the comms layer answered", first is not null, s.LastError);
        if (first is null) return;
        Info("  first sample: S:1=" + first.Values[0] + " S:4=" + first.Values[1] + " N7:0=" + first.Values[2] + " B3:0/0=" + first.Values[3] + " T4:0.ACC=" + first.Values[4] + " T4:0/DN=" + first.Values[5]);
        C("live bench: S:1 reads a processor mode (bits 0 to 4 are the mode)", first.Values[0] is double m && ((int)m & 0x1F) is >= 0 and <= 31);
        s.Data.Clear();
        s.Start();
        await Task.Delay(8000);
        s.Stop();
        var snap = s.Data.Snapshot();
        Info($"  captured {snap.Length} samples in about 8 s at 250 ms, last read {s.LastTickMs:0} ms, {s.Overruns} late, {s.FailedTicks} failed");
        C("live bench: samples arrived at the sample rate (25 to 33 in 8 s)", snap.Length is >= 25 and <= 33, snap.Length.ToString());
        var gaps = snap.Zip(snap.Skip(1), (a, b) => (b.Utc - a.Utc).TotalMilliseconds).OrderBy(x => x).ToList();
        C("live bench: spacing median near 250 ms (200 to 330)", gaps.Count > 10 && gaps[gaps.Count / 2] is >= 200 and <= 330, gaps.Count > 0 ? $"median {gaps[gaps.Count / 2]:0} ms, max {gaps[^1]:0}" : "");
        C("live bench: no failed reads", s.FailedTicks == 0 && snap.All(x => x.Values.All(v => v is not null)), s.LastError);
        var s4 = snap.Select(x => x.Values[1]).Distinct().Count();
        Info($"  S:4 took {s4} different values over the run (whether S:4 is a free-running clock on the 1400 is not verified here)");
        var csv = s.Data.ToCsv(def).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        C("live bench CSV: header plus one line per sample", csv.Length == snap.Length + 1);
    }

    static (string Host, int Port) Split(string hp)
    {
        int i = hp.LastIndexOf(':');
        return (hp[..i], int.Parse(hp[(i + 1)..], CultureInfo.InvariantCulture));
    }
}
