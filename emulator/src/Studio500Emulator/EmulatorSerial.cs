using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Studio500.Core.Studio;
using Studio500.Ladder;
using Studio500Emulator.MachineSim;

namespace Studio500Emulator;

/// <summary>
/// Per-instance CIP serial for the MicroLogix 1400 model (Emulator 1.4.1).
/// ET: serial numbers are PLC specific; a site can have many machines, so no emulator
/// defaults to the bench unit's serial 404F03C6.
///
/// Resolution, first match wins:
///   1. <c>--serial HEX</c> (source "set (--serial)").
///   2. Optional <c>serial</c> in the existing per-PLC sidecar NAME.controller.json (same file Studio 500 already
///      uses for the catalog; source "set (controller.json)").
///   3. An explicit bench 1400 image or profile (folder name starts with bench1400, or the folder's SOURCE.txt
///      names the captured bench serial): 404F03C6, source "bench image".
///   4. Otherwise a generated serial, stable for this instance across restarts, saved under the Studio 500 state
///      directory (the parent of <see cref="RunStateFiles.Dir"/>), source "generated".
///
/// Generated serials are recognizable as emulator serials: the first two little-endian bytes are ASCII 'E' and 'M'
/// (the same convention as the 1100 download identity "EMU1" = 0x31554D45). Displayed as eight hex digits, for
/// example 454D3A91. The bench serial and EMU1 are never generated. Two instance keys never share one stored serial;
/// a second live instance that would use a serial already held by another live instance is refused.
/// </summary>
public static class EmulatorSerial
{
    public const uint Marker = 0x4D45; // little-endian "EM"
    public const string SourceFlag = "set (--serial)";
    public const string SourceSidecar = "set (controller.json)";
    public const string SourceBench = "bench image";
    public const string SourceGenerated = "generated";
    public const string SourceSet = "set";

    /// <summary>Tests and tools may point the store at a temp folder. Also read from STUDIO500_EMU_SERIAL_DIR.</summary>
    public static string? DirectoryOverride { get; set; }

    // In-process live instances. All tests share one pid, so pid-alive is not enough to tell two hosts apart.
    static readonly object LiveGate = new();
    static readonly Dictionary<string, uint> Live = new(StringComparer.Ordinal);

    public static void RegisterLive(string key, uint serial)
    {
        lock (LiveGate)
        {
            foreach (var kv in Live)
                if (kv.Value == serial && !string.Equals(kv.Key, key, StringComparison.Ordinal)
                    && !BenchShareAllowed(serial, key, kv.Key))
                    throw new InvalidDataException("Serial " + Format(serial) + " is already used by a running emulator instance. Each PLC has its own serial; pick a different value.");
            Live[key] = serial;
        }
    }

    public static void UnregisterLive(string key)
    {
        lock (LiveGate) Live.Remove(key);
    }

    static bool BenchShareAllowed(uint serial, string key, string otherKey)
        => serial == Ml1400Bench.BenchSerial; // the bench profile may be loaded more than once; it is the same PLC identity

    public sealed record Resolved(uint Value, string Source, string Key, bool Generated);

    public static string Format(uint serial) => serial.ToString("X8");

    public static bool TryParse(string? text, out uint serial)
    {
        serial = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim();
        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) t = t[2..];
        return uint.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out serial);
    }

    /// <summary>True when the four-byte serial starts with ASCII "EM" (generated or the 1100 "EMU1" placeholder).</summary>
    public static bool IsEmulatorPattern(uint serial) => (serial & 0xFFFF) == Marker;

    public static bool IsReserved(uint serial)
        => serial == 0 || serial == Ml1400Bench.BenchSerial || serial == Ml1400Model.IdentitySerialPlaceholder;

    /// <summary>
    /// A bench 1400 image or profile was chosen explicitly: the upload folder name starts with "bench1400", or it is
    /// a 1400 upload folder whose SOURCE.txt names the captured bench serial. A 1766 catalog or a station program
    /// alone is not enough.
    /// </summary>
    public static bool IsBenchImage(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string full;
        try { full = Path.GetFullPath(path); } catch (Exception) { return false; }
        string name = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (name.StartsWith("bench1400", StringComparison.OrdinalIgnoreCase)) return true;
        if (!Directory.Exists(full) || !Image1400.LooksLike1400Folder(full)) return false;
        string src = Path.Combine(full, "SOURCE.txt");
        if (!File.Exists(src)) return false;
        try { return File.ReadAllText(src).Contains("404F03C6", StringComparison.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    public static string InstanceKey(string? programPath, string bind, int port)
    {
        string prog;
        try { prog = string.IsNullOrWhiteSpace(programPath) ? "" : Path.GetFullPath(programPath); }
        catch (Exception) { prog = programPath ?? ""; }
        return prog.Replace('\\', '/').TrimEnd('/') + "@" + bind + ":" + port.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public static string StoreDir()
    {
        if (DirectoryOverride is { Length: > 0 } o) return o;
        if (Environment.GetEnvironmentVariable("STUDIO500_EMU_SERIAL_DIR") is { Length: > 0 } e) return e;
        // Same Studio 500 state root as run-state files (~/.local/state/studio500 or %LOCALAPPDATA%\studio500).
        var run = RunStateFiles.Dir();
        var parent = Path.GetDirectoryName(run);
        return string.IsNullOrEmpty(parent) ? Path.Combine(run, "emulator-serials") : Path.Combine(parent, "emulator-serials");
    }

    public static string StorePath() => Path.Combine(StoreDir(), "serials.json");

    public static Resolved Resolve(string? programPath, string bind, int port, uint? flagSerial, int? pid = null)
    {
        string key = InstanceKey(programPath, bind, port);
        if (flagSerial is uint f)
        {
            EnsureUnique(f, key, liveOnly: true);
            Save(key, f, SourceFlag, programPath, port, pid);
            return new Resolved(f, SourceFlag, key, false);
        }
        if (TryReadSidecar(programPath, out uint side))
        {
            EnsureUnique(side, key, liveOnly: true);
            Save(key, side, SourceSidecar, programPath, port, pid);
            return new Resolved(side, SourceSidecar, key, false);
        }
        if (IsBenchImage(programPath))
        {
            EnsureUnique(Ml1400Bench.BenchSerial, key, liveOnly: true);
            Save(key, Ml1400Bench.BenchSerial, SourceBench, programPath, port, pid);
            return new Resolved(Ml1400Bench.BenchSerial, SourceBench, key, false);
        }
        var store = Load();
        if (store.TryGetValue(key, out var existing) && TryParse(existing.Serial, out uint kept) && !IsReserved(kept))
        {
            EnsureUnique(kept, key, liveOnly: true);
            Save(key, kept, string.IsNullOrEmpty(existing.Source) ? SourceGenerated : existing.Source, programPath, port, pid);
            string src = string.IsNullOrEmpty(existing.Source) ? SourceGenerated : existing.Source;
            return new Resolved(kept, src, key, src == SourceGenerated);
        }
        uint gen = Generate(key, store);
        Save(key, gen, SourceGenerated, programPath, port, pid);
        return new Resolved(gen, SourceGenerated, key, true);
    }

    /// <summary>A person or API sets the serial for this instance. Persists in the state file and, when the program is an .SLC with or without a sidecar, in NAME.controller.json.</summary>
    public static Resolved Set(string? programPath, string bind, int port, uint serial, int? pid = null)
    {
        if (IsReserved(serial) && serial != Ml1400Bench.BenchSerial)
            throw new InvalidDataException("Serial " + Format(serial) + " is reserved for the 1100 emulator identity (EMU1). Choose another value.");
        if (serial == 0) throw new InvalidDataException("Serial 00000000 is not used.");
        string key = InstanceKey(programPath, bind, port);
        EnsureUnique(serial, key, liveOnly: false);
        if (!string.IsNullOrWhiteSpace(programPath) && File.Exists(programPath)
            && programPath.EndsWith(".slc", StringComparison.OrdinalIgnoreCase))
            WriteSidecarSerial(programPath, serial);
        string src = serial == Ml1400Bench.BenchSerial && IsBenchImage(programPath) ? SourceBench : SourceSet;
        Save(key, serial, src, programPath, port, pid);
        return new Resolved(serial, src, key, false);
    }

    public static uint Generate(string key, Dictionary<string, Entry>? store = null)
    {
        store ??= Load();
        var taken = new HashSet<uint>();
        foreach (var e in store.Values) if (TryParse(e.Serial, out uint s)) taken.Add(s);
        taken.Add(Ml1400Bench.BenchSerial);
        taken.Add(Ml1400Model.IdentitySerialPlaceholder);
        taken.Add(0);
        // Stable 16-bit seed from the instance key; walk forward on a collision so two keys never share a value.
        ushort seed = UniqueSeed(key);
        for (int i = 0; i < 0x10000; i++)
        {
            ushort n = (ushort)(seed + i);
            if (n == 0) continue;
            uint serial = Marker | ((uint)n << 16);
            if (!taken.Contains(serial)) return serial;
        }
        throw new InvalidOperationException("No free generated emulator serial remains (all 454Dxxxx values are taken).");
    }

    static ushort UniqueSeed(string key)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        ushort n = (ushort)(hash[0] | (hash[1] << 8));
        return n == 0 ? (ushort)1 : n;
    }

    public static void EnsureUnique(uint serial, string key, bool liveOnly)
    {
        if (serial == Ml1400Bench.BenchSerial)
            return; // reserved for the bench profile; station programs never reach here unless someone passed --serial 404F03C6
        lock (LiveGate)
        {
            foreach (var kv in Live)
                if (kv.Value == serial && !string.Equals(kv.Key, key, StringComparison.Ordinal))
                    throw new InvalidDataException("Serial " + Format(serial) + " is already used by a running emulator instance ("
                        + kv.Key + "). Each PLC has its own serial; pick a different value.");
        }
        int self = Environment.ProcessId;
        foreach (var e in Load().Values)
        {
            if (!TryParse(e.Serial, out uint s) || s != serial) continue;
            if (string.Equals(e.Key, key, StringComparison.Ordinal)) continue;
            bool live = e.Pid is int p && p != self && PidIsLive(p);
            if (liveOnly && !live) continue;
            if (liveOnly) continue; // same-process stored entries are covered by the Live map
            throw new InvalidDataException("Serial " + Format(serial) + " is already used by another emulator instance ("
                + (string.IsNullOrEmpty(e.Program) ? e.Key : e.Program) + ", port " + e.Port + "). Each PLC has its own serial; pick a different value.");
        }
    }

    public static bool PidIsLive(int pid)
    {
        if (pid <= 0) return false;
        try { var p = System.Diagnostics.Process.GetProcessById(pid); return !p.HasExited; }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    public static bool TryReadSidecar(string? slcPath, out uint serial)
    {
        serial = 0;
        if (string.IsNullOrWhiteSpace(slcPath) || !File.Exists(slcPath)) return false;
        try
        {
            var path = ControllerSidecar.PathFor(slcPath);
            if (!File.Exists(path)) return false;
            using var d = JsonDocument.Parse(File.ReadAllText(path));
            var r = d.RootElement;
            if (!r.TryGetProperty("schema", out var sch) || sch.GetString() != ControllerSidecar.SchemaName) return false;
            if (!r.TryGetProperty("serial", out var s)) return false;
            return TryParse(s.ValueKind == JsonValueKind.String ? s.GetString() : s.ToString(), out serial);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException) { return false; }
    }

    /// <summary>Merge a serial into NAME.controller.json, keeping the catalog and any other fields. Creates the sidecar only when a catalog is already known, or writes serial alone with the studio500.controller schema.</summary>
    public static void WriteSidecarSerial(string slcPath, uint serial)
    {
        var path = ControllerSidecar.PathFor(slcPath);
        string catalog = ControllerSidecar.TryRead(slcPath) ?? "";
        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (File.Exists(path))
        {
            try
            {
                using var d = JsonDocument.Parse(File.ReadAllText(path));
                if (d.RootElement.ValueKind == JsonValueKind.Object)
                    foreach (var p in d.RootElement.EnumerateObject()) values[p.Name] = p.Value.Clone();
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { /* rewrite a valid sidecar */ }
        }
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("schema", ControllerSidecar.SchemaName);
            w.WriteNumber("version", values.TryGetValue("version", out var ver) && ver.TryGetInt32(out int v) ? v : 1);
            if (!string.IsNullOrEmpty(catalog)) w.WriteString("catalog", catalog);
            else if (values.TryGetValue("catalog", out var c) && c.ValueKind == JsonValueKind.String) w.WriteString("catalog", c.GetString());
            w.WriteString("serial", Format(serial));
            foreach (var kv in values)
                if (kv.Key is not ("schema" or "version" or "catalog" or "serial")) kv.Value.WriteTo(w);
            w.WriteEndObject();
        }
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, stream.ToArray());
    }

    public static void ReleaseLive(string key)
    {
        var store = Load();
        if (!store.TryGetValue(key, out var e)) return;
        e.Pid = null;
        WriteStore(store);
    }

    static readonly object Gate = new();

    public sealed class Entry
    {
        public string Key { get; set; } = "";
        public string Serial { get; set; } = "";
        public string Source { get; set; } = "";
        public string? Program { get; set; }
        public int Port { get; set; }
        public int? Pid { get; set; }
    }

    static Dictionary<string, Entry> Load()
    {
        lock (Gate)
        {
            try
            {
                var path = StorePath();
                if (!File.Exists(path)) return new Dictionary<string, Entry>(StringComparer.Ordinal);
                var list = JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(path)) ?? new();
                var d = new Dictionary<string, Entry>(StringComparer.Ordinal);
                foreach (var e in list) if (!string.IsNullOrEmpty(e.Key)) d[e.Key] = e;
                return d;
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                return new Dictionary<string, Entry>(StringComparer.Ordinal);
            }
        }
    }

    static void Save(string key, uint serial, string source, string? program, int port, int? pid)
    {
        lock (Gate)
        {
            var store = LoadUnlocked();
            store[key] = new Entry { Key = key, Serial = Format(serial), Source = source, Program = program, Port = port, Pid = pid };
            WriteStoreUnlocked(store);
        }
    }

    static Dictionary<string, Entry> LoadUnlocked()
    {
        try
        {
            var path = StorePath();
            if (!File.Exists(path)) return new Dictionary<string, Entry>(StringComparer.Ordinal);
            var list = JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(path)) ?? new();
            var d = new Dictionary<string, Entry>(StringComparer.Ordinal);
            foreach (var e in list) if (!string.IsNullOrEmpty(e.Key)) d[e.Key] = e;
            return d;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new Dictionary<string, Entry>(StringComparer.Ordinal);
        }
    }

    static void WriteStore(Dictionary<string, Entry> store)
    {
        lock (Gate) WriteStoreUnlocked(store);
    }

    static void WriteStoreUnlocked(Dictionary<string, Entry> store)
    {
        var dir = StoreDir();
        Directory.CreateDirectory(dir);
        var path = StorePath();
        var tmp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(store.Values.ToList(), new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, path, overwrite: true);
    }
}
