using Studio500Emulator.MachineSim;
using System.Net;
using System.Runtime.InteropServices;
using Studio500Emulator;

namespace Studio500Emulator.Tests;

/// <summary>
/// Optional integration against a libplctag .so already on the box (not a new package).
/// Looks at LIBPLCTAG_SO, then known Studio500 build outputs. No traffic off loopback.
/// </summary>
public static class LibPlcTagNative
{
    public static string? FindLibrary()
    {
        string? env = Environment.GetEnvironmentVariable("LIBPLCTAG_SO");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env)) return PrivateCopy(env);
        // The libplctag.so that the Server or Client build copies to its output, found from the repository root.
        var candidates = new List<string>();
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (!File.Exists(Path.Combine(dir.FullName, "src", "Studio500.sln"))) continue;
            candidates.Add(Path.Combine(dir.FullName, "src", "Studio500.Server", "bin", "Release", "net10.0", "libplctag.so"));
            candidates.Add(Path.Combine(dir.FullName, "src", "Studio500.Client", "bin", "Release", "net10.0", "libplctag.so"));
            break;
        }
        string? found = candidates.FirstOrDefault(File.Exists);
        return found is null ? null : PrivateCopy(found);
    }

    private static string? _copy;

    /// <summary>
    /// Map a private copy, never the Studio500 bin file itself: libplctag.NativeImport 1.1.0 (before the suite's PlctagNative fix)
    /// rewrote libplctag.so in place on every start, which would change pages under this process. The copy is read-only
    /// use of the source (File.Copy), one per test process, deleted at exit.
    /// </summary>
    private static string PrivateCopy(string source)
    {
        if (_copy is not null && File.Exists(_copy)) return _copy;
        string dst = Path.Combine(Path.GetTempPath(), $"studio500-emu-tests-libplctag-{Environment.ProcessId}.so");
        File.Copy(source, dst, overwrite: true);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { File.Delete(dst); } catch { } };
        return _copy = dst;
    }

    public static void RunAgainst(string soPath, string slcPath)
    {
        using var host = EmulatorHost.FromSlc(slcPath);
        host.Data.SetWord(7, BenchFiles.TypeN, 0, 0, 7);
        host.Data.SetWord(3, BenchFiles.TypeB, 0, 0, 0x0002);
        host.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        int port = host.Enip!.Port;
        using var lib = new TagLib(soPath);
        string gw = "127.0.0.1:" + port;

        int n7 = lib.Create($"protocol=ab_eip&gateway={gw}&plc=micrologix&name=N7:0");
        try
        {
            lib.Check("create N7", n7);
            lib.Check("read N7", lib.Read(n7));
            short v = lib.GetInt16(n7, 0);
            if (v != 7) throw new Exception("libplctag N7 read expected 7, got " + v);
            lib.SetInt16(n7, 0, 88);
            lib.Check("write N7", lib.Write(n7));
            lib.Check("reread N7", lib.Read(n7));
            v = lib.GetInt16(n7, 0);
            if (v != 88) throw new Exception("libplctag N7 write expected 88, got " + v);
        }
        finally { lib.Destroy(n7); }

        int t4 = lib.Create($"protocol=ab_eip&gateway={gw}&plc=micrologix&name=T4:0");
        try
        {
            lib.Check("create T4", t4);
            lib.Check("read T4", lib.Read(t4));
            int size = lib.GetSize(t4);
            if (size < 6) throw new Exception("libplctag T4:0 size expected at least 6, got " + size);
            short pre = lib.GetInt16(t4, 2);
            if (pre != 100) throw new Exception("libplctag T4:0.PRE expected 100, got " + pre);
        }
        finally { lib.Destroy(t4); }

        int bit = lib.Create($"protocol=ab_eip&gateway={gw}&plc=micrologix&name=B3:0/0");
        try
        {
            lib.Check("create B3:0/0", bit);
            lib.SetBit(bit, 0, 1);
            lib.Check("write B3:0/0", lib.Write(bit));
        }
        finally { lib.Destroy(bit); }

        ushort b3 = host.Data.GetWord(3, BenchFiles.TypeB, 0, 0);
        if (b3 != 0x0003)
            throw new Exception("After libplctag bit write, B3 should be 0x0003 (bit 1 preserved), got 0x" + b3.ToString("X4"));
        if (host.Data.GetInt(7, BenchFiles.TypeN, 0, 0) != 88)
            throw new Exception("N7 not 88 after libplctag write");
    }

    /// <summary>
    /// libplctag 2.x addressing of expansion slots against the slot-aware data table (SLOTS.SLC layout):
    /// I:1.0, I:3.2 and O:2.0 must land on slot data, which shows libplctag encodes them as element = slot,
    /// sub = word. This is libplctag against the emulator, not a capture from a real 1763 with modules.
    /// </summary>
    public static void RunExpansionAgainst(string soPath, string slcPath, IoLayout layout)
    {
        using var host = EmulatorHost.FromSlc(slcPath, null, layout);
        host.Data.SetWord(1, BenchFiles.TypeI, 1, 0, 0x1234);
        host.Data.SetWord(1, BenchFiles.TypeI, 3, 2, 777);
        host.Data.SetWord(1, BenchFiles.TypeI, 0, 1, 0x0055); // would be read if element were a word offset
        host.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        string gw = "127.0.0.1:" + host.Enip!.Port;
        using var lib = new TagLib(soPath);
        foreach (var (name, want) in new[] { ("I:1.0", (short)0x1234), ("I:3.2", (short)777) })
        {
            int t = lib.Create($"protocol=ab_eip&gateway={gw}&plc=micrologix&name={name}");
            try
            {
                lib.Check("create " + name, t);
                lib.Check("read " + name, lib.Read(t));
                short v = lib.GetInt16(t, 0);
                if (v != want) throw new Exception($"libplctag {name} expected {want}, got {v}");
            }
            finally { lib.Destroy(t); }
        }
        int o = lib.Create($"protocol=ab_eip&gateway={gw}&plc=micrologix&name=O:2.0");
        try
        {
            lib.Check("create O:2.0", o);
            lib.SetInt16(o, 0, 0x0020);
            lib.Check("write O:2.0", lib.Write(o));
        }
        finally { lib.Destroy(o); }
        if (host.Data.GetWord(0, BenchFiles.TypeO, 2, 0) != 0x0020) throw new Exception("O:2.0 not written to slot 2");
        if (host.Data.GetWord(0, BenchFiles.TypeO, 0, 2) != 0) throw new Exception("O:2.0 write landed in O:0.2");
    }

    private sealed class TagLib : IDisposable
    {
        private readonly IntPtr _handle;
        private readonly DelegateCreate _create;
        private readonly DelegateInt _destroy, _read, _write, _status, _size;
        private readonly DelegateGetI16 _getI16;
        private readonly DelegateSetI16 _setI16;
        private readonly DelegateSetBit _setBit;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DelegateCreate(IntPtr attrib, int timeout);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DelegateInt(int tag);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DelegateInt2(int tag, int timeout);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate short DelegateGetI16(int tag, int offset);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DelegateSetI16(int tag, int offset, short val);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DelegateSetBit(int tag, int offsetIndex, int value);

        public TagLib(string path)
        {
            _handle = NativeLibrary.Load(path);
            _create = Get<DelegateCreate>("plc_tag_create");
            _destroy = Get<DelegateInt>("plc_tag_destroy");
            _read = Get<DelegateInt>("plc_tag_read"); // actually (tag, timeout) - fix below
            _write = Get<DelegateInt>("plc_tag_write");
            _status = Get<DelegateInt>("plc_tag_status");
            _size = Get<DelegateInt>("plc_tag_get_size");
            _getI16 = Get<DelegateGetI16>("plc_tag_get_int16");
            _setI16 = Get<DelegateSetI16>("plc_tag_set_int16");
            _setBit = Get<DelegateSetBit>("plc_tag_set_bit");
            _read2 = Get<DelegateInt2>("plc_tag_read");
            _write2 = Get<DelegateInt2>("plc_tag_write");
        }

        private readonly DelegateInt2 _read2;
        private readonly DelegateInt2 _write2;

        private T Get<T>(string name) where T : Delegate
            => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_handle, name));

        public int Create(string attrib)
        {
            var p = Marshal.StringToCoTaskMemUTF8(attrib);
            try { return _create(p, 5000); }
            finally { Marshal.FreeCoTaskMem(p); }
        }

        public int Read(int tag) => _read2(tag, 5000);
        public int Write(int tag) => _write2(tag, 5000);
        public short GetInt16(int tag, int off) => _getI16(tag, off);
        public void SetInt16(int tag, int off, short v) => _setI16(tag, off, v);
        public void SetBit(int tag, int off, int v) => _setBit(tag, off, v);
        public int GetSize(int tag) => _size(tag);
        public void Destroy(int tag) { if (tag > 0) _destroy(tag); }

        public void Check(string what, int rc)
        {
            if (rc < 0) throw new Exception("libplctag " + what + " rc=" + rc);
        }

        public void Dispose()
        {
            if (_handle != IntPtr.Zero) NativeLibrary.Free(_handle);
        }
    }
}
