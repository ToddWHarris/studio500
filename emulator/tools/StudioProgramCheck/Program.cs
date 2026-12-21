using Studio500.Ladder;
using Studio500Emulator;

// Loads every .SLC given (file or folder) in the emulator, lists the controller, expansion cards and mnemonics,
// then scans it in Remote Run. Offline only: no sockets are opened.
var paths = new List<string>();
foreach (var a in args)
{
    if (Directory.Exists(a)) paths.AddRange(Directory.GetFiles(a, "*.SLC").OrderBy(x => x));
    else paths.Add(a);
}
int bad = 0;
foreach (var p in paths)
{
    Console.WriteLine("== " + Path.GetFileName(p));
    try
    {
        var cat = SlcCatalogGuess(p);
        var r = ModelLoader.Load(p, cat, null, new SysClock());
        using var h = r.Host;
        var lay = h.Io.Layout;
        Console.WriteLine($"  controller {lay.Catalog} I:0 {lay.EmbeddedInputWords}w O:0 {lay.EmbeddedOutputWords}w, layout from {r.LayoutSource}");
        foreach (var m in lay.Expansion) Console.WriteLine($"  slot {m.Slot}: {m.Catalog}  in {m.Inputs.Count}w out {m.Outputs.Count}w");
        var counts = new SortedDictionary<string, int>();
        foreach (var f in h.Program.Files) foreach (var rung in f.Rungs) foreach (var (ins, _) in LadderApi.Walk(rung.Elements)) counts[ins.Mnemonic] = counts.GetValueOrDefault(ins.Mnemonic) + 1;
        Console.WriteLine("  mnemonics: " + string.Join(", ", counts.Select(kv => kv.Key + "x" + kv.Value)));
        var un = ProgramLoader.UnmappedMnemonics(h.Program);
        Console.WriteLine("  not in SupportedMnemonics: " + (un.Count == 0 ? "none" : string.Join(", ", un)));
        h.SetProcessorMode(EmulatorHost.FaceplateMode.RemoteRun);
        for (int i = 0; i < 300; i++) h.Engine.ScanOnce();
        Console.WriteLine($"  scanned {h.Engine.ScanCount} scans, S2:6 = 0x{h.Data.GetWord(2, 0x84, 6, 0):X4}");
    }
    catch (Exception ex) { bad++; Console.WriteLine("  FAILED: " + ex.GetType().Name + ": " + ex.Message.Split('\n')[0]); }
}
return bad;

static string? SlcCatalogGuess(string p)
{
    var slc = Studio500Emulator.MachineSim.SlcIoConfig.TryRead(p);
    return slc?.Is1400 == true ? "1766-L32BWA" : null;
}
sealed class SysClock : TimeProvider { }
