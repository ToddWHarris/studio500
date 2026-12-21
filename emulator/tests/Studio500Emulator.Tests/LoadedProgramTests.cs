using System.Text.Json;
using Studio500Emulator;

namespace Studio500Emulator.Tests;

/// <summary>Emulator 1.1.6: which program is loaded is shown in the header, the title bar and /health.</summary>
public static partial class Program
{
    private static void RunLoadedProgramTests()
    {
        Run("1.1.6: LoadedProgramText: name, file (when different), catalog; cleared shows (no program loaded)", () =>
        {
            Assert(new Version(EmulatorRevision.Version) >= new Version("1.2.0"), EmulatorRevision.Version);
            Assert(EmulatorRevision.LoadedProgramText(false, "STATION-01", "/p/STATION-01.s5l", "1763-L16BWA") == "STATION-01  \u00b7  1763-L16BWA", "same base name");
            Assert(EmulatorRevision.LoadedProgramText(false, "BENCH_R0", "/p/BENCH_R0_ML1100.SLC", "1763-L16BWA") == "BENCH_R0  \u00b7  BENCH_R0_ML1100.SLC  \u00b7  1763-L16BWA", "different file");
            Assert(EmulatorRevision.LoadedProgramText(true, "X", "/p/X.SLC", "1763-L16BWA") == "(no program loaded)", "cleared");
            Assert(EmulatorRevision.WindowTitle("Studio 500 Emulator", "BENCH_R0", "REMOTE RUN", true) == "Studio 500 Emulator - BENCH_R0 - REMOTE RUN", "title");
        });
        Run("1.1.6: /health program block names the loaded program; after Clear Processor Memory it says (no program loaded)", () =>
        {
            using var host = NewHostPaused();
            using (var h = JsonDocument.Parse(host.HealthJson()))
            {
                var p = h.RootElement.GetProperty("program");
                Assert(p.GetProperty("loaded").GetBoolean() && p.GetProperty("text").GetString() == host.LoadedProgramText() && host.LoadedProgramText() != EmulatorRevision.NoProgramText, p.ToString());
            }
            Assert(host.TakeSnapshot().LoadedProgram == host.LoadedProgramText(), "snapshot carries the text");
            host.SetProcessorMode(EmulatorHost.FaceplateMode.RemoteProgram);
            host.ClearProcessorMemory();
            using var h2 = JsonDocument.Parse(host.HealthJson());
            var p2 = h2.RootElement.GetProperty("program");
            Assert(!p2.GetProperty("loaded").GetBoolean() && p2.GetProperty("text").GetString() == "(no program loaded)" && p2.GetProperty("path").ValueKind == JsonValueKind.Null, p2.ToString());
        });
    }
}
