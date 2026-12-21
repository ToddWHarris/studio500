// Fixture locations for emulator tests. Each locator tries, in order:
//   1. an environment variable,
//   2. a folder inside this repository (data/fixtures/...),
//   3. STUDIO500_BENCH_DIR, a folder of your own bench files (same relative layout as named at each call).
// When none exists the returned path does not exist, and the test reports "skipped: ... not present".
using Studio500.Ladder;

namespace Studio500Emulator.Tests;

public static partial class Program
{
    /// <summary>A made-up sample MicroLogix 1400 program (the blank Studio 500 New Project program, no logic).</summary>
    private static readonly string Sample1400Slc = FixturePaths.SampleMl1400Slc();

    /// <summary>The made-up sample 1400 program on the 1766-L32BWA model.</summary>
    private static ModelLoader.Result LoadSample1400(TimeProvider? clock = null) => ModelLoader.Load(Sample1400Slc, "1766-L32BWA", null, clock);

    static class FixturePaths
    {
        static IEnumerable<string> Ancestors()
        {
            foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
                for (var d = new DirectoryInfo(start); d is not null && d.Parent is not null; d = d.Parent)
                    yield return d.FullName;
        }

        /// <summary>STUDIO500_BENCH_DIR/relative, or null when the variable is not set.</summary>
        public static string? Bench(string relative)
        {
            var root = Env("STUDIO500_BENCH_DIR");
            return root is null ? null : Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        }

        /// <summary>The candidate paths that are set (null entries, from an unset STUDIO500_BENCH_DIR, are dropped).</summary>
        public static string[] Candidates(params string?[] candidates) =>
            candidates.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c!).ToArray();

        static string? Env(string name)
        {
            var v = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        }

        static string? _sample1400;

        /// <summary>Writes the made-up sample 1400 program (BlankProgram, ML1400) once per test run into the temp folder.</summary>
        public static string SampleMl1400Slc()
        {
            if (_sample1400 is not null) return _sample1400;
            var dir = Path.Combine(Path.GetTempPath(), "studio500-emu-tests-sample-" + Environment.ProcessId);
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "SAMPLE1400.SLC");
            BlankProgram.WriteFile(path, "ML1400", "SAMPLE1400");
            return _sample1400 = path;
        }
    }
}
