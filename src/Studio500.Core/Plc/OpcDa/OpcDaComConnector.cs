// Copyright (c) Bartlow Enterprises. All rights reserved.
// Our own COM interop for OPC DA 2.05a (IOPCServer, IOPCItemMgt, IOPCSyncIO, IOPCBrowseServerAddressSpace).
// No new package, no OPC Foundation .NET API, no install. Needs the OPC Core Components proxy/stub (opcproxy.dll),
// which RSLinx Classic installs. Windows only.
//
// Bitness: RSLinx Classic's OPC server is a 32-bit out-of-process COM server (LocalServer32 under WOW6432Node), so a
// 64-bit client cannot find the class in its own registry view. CLSCTX_ACTIVATE_32_BIT_SERVER makes the activation look in
// the 32-bit view. The interfaces cross the process boundary through opcproxy.dll (registered in both views).
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Studio500.Core.Plc.OpcDa;

public sealed class OpcDaComConnector : IOpcDaConnector
{
    public static readonly OpcDaComConnector Instance = new();

    public string? PlatformRefusal => OperatingSystem.IsWindows() ? null : "OPC DA needs Windows (COM). This computer is not Windows.";

    public bool IsRegistered(string progId)
    {
        if (!OperatingSystem.IsWindows()) return false;
        return Registered(progId);
    }

    [SupportedOSPlatform("windows")]
    static bool Registered(string progId)
    {
        try
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var k = hklm.OpenSubKey(@"SOFTWARE\Classes\" + progId + @"\CLSID");
                if (k?.GetValue("") is string) return true;
            }
        }
        catch { /* treat as not registered */ }
        return false;
    }

    public IOpcDaSession Connect(string progId)
    {
        if (PlatformRefusal is string p) throw new OpcDaUnavailableException(p);
        return ConnectWindows(progId);
    }

    [SupportedOSPlatform("windows")]
    static IOpcDaSession ConnectWindows(string progId)
    {
        int hr = NativeMethods.CLSIDFromProgID(progId, out Guid clsid);
        if (hr != 0) throw new OpcDaUnavailableException("OPC server '" + progId + "' is not registered on this computer (" + OpcDaText.HResult(hr) + ").");
        Guid iid = typeof(IOPCServer).GUID;
        // Local server only (never the 32-bit in-proc RSOPCCON.DLL), and look in the 32-bit registry view when we are 64-bit.
        uint ctx = NativeMethods.CLSCTX_LOCAL_SERVER | (Environment.Is64BitProcess ? NativeMethods.CLSCTX_ACTIVATE_32_BIT_SERVER : 0u);
        hr = NativeMethods.CoCreateInstance(ref clsid, IntPtr.Zero, ctx, ref iid, out object? obj);
        if (hr != 0 || obj is null)
            throw new OpcDaUnavailableException("Could not start OPC server '" + progId + "': " + OpcDaText.HResult(hr)
                + (unchecked((uint)hr) == 0x80080005 ? ". RSLinx Classic did not start; it may need a license edition with OPC, or its first start is waiting for a user." : ""));
        return new OpcDaComSession(progId, (IOPCServer)obj);
    }

    internal static class NativeMethods
    {
        public const uint CLSCTX_LOCAL_SERVER = 0x4;
        public const uint CLSCTX_ACTIVATE_32_BIT_SERVER = 0x40000;
        [DllImport("ole32.dll", CharSet = CharSet.Unicode)] public static extern int CLSIDFromProgID(string progId, out Guid clsid);
        [DllImport("ole32.dll")] public static extern int CoCreateInstance(ref Guid rclsid, IntPtr outer, uint ctx, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object? ppv);
        [DllImport("ole32.dll")] public static extern void CoTaskMemFree(IntPtr p);
        [DllImport("oleaut32.dll")] public static extern int VariantClear(IntPtr pvarg);
    }
}

[ComImport, Guid("39c13a4d-011e-11d0-9675-0020afd8adb3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IOPCServer
{
    void AddGroup([MarshalAs(UnmanagedType.LPWStr)] string szName, [MarshalAs(UnmanagedType.Bool)] bool bActive, int dwRequestedUpdateRate, int hClientGroup,
        IntPtr pTimeBias, IntPtr pPercentDeadband, int dwLCID, out int phServerGroup, out int pRevisedUpdateRate,
        ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppUnk);
    void GetErrorString(int dwError, int dwLocale, [MarshalAs(UnmanagedType.LPWStr)] out string ppString);
    void GetGroupByName([MarshalAs(UnmanagedType.LPWStr)] string szName, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppUnk);
    void GetStatus(out IntPtr ppServerStatus);
    void RemoveGroup(int hServerGroup, [MarshalAs(UnmanagedType.Bool)] bool bForce);
    void CreateGroupEnumerator(int dwScope, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppUnk);
}

[ComImport, Guid("39c13a54-011e-11d0-9675-0020afd8adb3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IOPCItemMgt
{
    [PreserveSig] int AddItems(int dwCount, IntPtr pItemArray, out IntPtr ppAddResults, out IntPtr ppErrors);
    [PreserveSig] int ValidateItems(int dwCount, IntPtr pItemArray, [MarshalAs(UnmanagedType.Bool)] bool bBlobUpdate, out IntPtr ppValidationResults, out IntPtr ppErrors);
    [PreserveSig] int RemoveItems(int dwCount, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] int[] phServer, out IntPtr ppErrors);
}

[ComImport, Guid("39c13a52-011e-11d0-9675-0020afd8adb3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IOPCSyncIO
{
    [PreserveSig] int Read(int dwSource, int dwCount, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] int[] phServer, out IntPtr ppItemValues, out IntPtr ppErrors);
    [PreserveSig] int Write(int dwCount, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] int[] phServer,
        [MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.Struct, SizeParamIndex = 0)] object[] pItemValues, out IntPtr ppErrors);
}

[ComImport, Guid("39c13a4f-011e-11d0-9675-0020afd8adb3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IOPCBrowseServerAddressSpace
{
    void QueryOrganization(out int pNameSpaceType);
    void ChangeBrowsePosition(int dwBrowseDirection, [MarshalAs(UnmanagedType.LPWStr)] string szString);
    [PreserveSig] int BrowseOPCItemIDs(int dwBrowseFilterType, [MarshalAs(UnmanagedType.LPWStr)] string szFilterCriteria, short vtDataTypeFilter, int dwAccessRightsFilter,
        [MarshalAs(UnmanagedType.Interface)] out System.Runtime.InteropServices.ComTypes.IEnumString? ppIEnumString);
    void GetItemID([MarshalAs(UnmanagedType.LPWStr)] string szItemDataID, [MarshalAs(UnmanagedType.LPWStr)] out string szItemID);
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
internal struct OPCITEMDEF
{
    [MarshalAs(UnmanagedType.LPWStr)] public string? szAccessPath;
    [MarshalAs(UnmanagedType.LPWStr)] public string szItemID;
    [MarshalAs(UnmanagedType.Bool)] public bool bActive;
    public int hClient;
    public int dwBlobSize;
    public IntPtr pBlob;
    public short vtRequestedDataType;
    public short wReserved;
}

[SupportedOSPlatform("windows")]
internal sealed class OpcDaComSession : IOpcDaSession
{
    static readonly Guid IidItemMgt = typeof(IOPCItemMgt).GUID;
    readonly IOPCServer _server;
    readonly object _gate = new();
    object? _groupObj;
    int _groupHandle;
    IOPCItemMgt? _items;
    IOPCSyncIO? _sync;
    readonly Dictionary<string, int> _handles = new(StringComparer.Ordinal);
    readonly Dictionary<string, int> _addErrors = new(StringComparer.Ordinal);
    bool _disposed;

    public string ProgId { get; }

    internal OpcDaComSession(string progId, IOPCServer server) { ProgId = progId; _server = server; }

    public OpcDaServerStatus GetStatus()
    {
        lock (_gate)
        {
            _server.GetStatus(out IntPtr p);
            try
            {
                // OPCSERVERSTATUS (x64): 3 FILETIME (24), dwServerState, dwGroupCount, dwBandWidth (12), 3 WORD (6) + WORD reserved (2) => 44, then pad to 48 for the pointer.
                int state = Marshal.ReadInt32(p, 24);
                int groups = Marshal.ReadInt32(p, 28);
                int major = Marshal.ReadInt16(p, 36), minor = Marshal.ReadInt16(p, 38), build = Marshal.ReadInt16(p, 40);
                int vendorOff = IntPtr.Size == 8 ? 48 : 44;
                IntPtr vp = Marshal.ReadIntPtr(p, vendorOff);
                string vendor = vp == IntPtr.Zero ? "" : (Marshal.PtrToStringUni(vp) ?? "");
                if (vp != IntPtr.Zero) OpcDaComConnector.NativeMethods.CoTaskMemFree(vp);
                return new OpcDaServerStatus(state, OpcDaText.State(state), vendor, major, minor, build, groups);
            }
            finally { OpcDaComConnector.NativeMethods.CoTaskMemFree(p); }
        }
    }

    void EnsureGroup()
    {
        if (_groupObj is not null) return;
        Guid iid = IidItemMgt;
        _server.AddGroup("Studio500", true, 250, 1, IntPtr.Zero, IntPtr.Zero, 0, out _groupHandle, out _, ref iid, out object g);
        _groupObj = g;
        _items = (IOPCItemMgt)g;
        _sync = (IOPCSyncIO)g;
    }

    static IReadOnlyList<string> BrowseAt(IOPCBrowseServerAddressSpace b, IReadOnlyList<string> path, int filter, int max)
    {
        b.QueryOrganization(out int org); // 1 hierarchical, 2 flat
        if (org == 1)
        {
            // OPC_BROWSE_TO "" = root. Some servers reject it (E_INVALIDARG); a fresh session starts at the root anyway.
            try { b.ChangeBrowsePosition(3, ""); } catch (ArgumentException) { } catch (COMException) { }
            foreach (var part in path) b.ChangeBrowsePosition(2, part); // OPC_BROWSE_DOWN
        }
        var list = new List<string>();
        int hr = b.BrowseOPCItemIDs(org == 1 ? filter : 3, "", 0, 0, out var en);
        if (hr < 0 || en is null) return list;
        var one = new string[1];
        IntPtr fetched = Marshal.AllocCoTaskMem(4);
        try
        {
            while (list.Count < max)
            {
                int got = en.Next(1, one, fetched);
                if (got != 0 || Marshal.ReadInt32(fetched) == 0) break;
                list.Add(one[0]);
            }
        }
        finally { Marshal.FreeCoTaskMem(fetched); }
        return list;
    }

    public IReadOnlyList<string> BrowseBranches(IReadOnlyList<string> path)
    {
        lock (_gate) { return BrowseAt((IOPCBrowseServerAddressSpace)_server, path, 1, 2000); }
    }

    public IReadOnlyList<string> BrowseLeaves(IReadOnlyList<string> path, int max = 500)
    {
        lock (_gate) { return BrowseAt((IOPCBrowseServerAddressSpace)_server, path, 2, max); }
    }

    int[] AddItems(IReadOnlyList<string> ids)
    {
        EnsureGroup();
        var fresh = ids.Where(i => !_handles.ContainsKey(i) && !_addErrors.ContainsKey(i)).Distinct(StringComparer.Ordinal).ToList();
        if (fresh.Count > 0)
        {
            int size = Marshal.SizeOf<OPCITEMDEF>();
            IntPtr arr = Marshal.AllocCoTaskMem(size * fresh.Count);
            try
            {
                for (int i = 0; i < fresh.Count; i++)
                {
                    var def = new OPCITEMDEF { szAccessPath = "", szItemID = fresh[i], bActive = true, hClient = i + 1, dwBlobSize = 0, pBlob = IntPtr.Zero, vtRequestedDataType = 0 };
                    Marshal.StructureToPtr(def, arr + i * size, false);
                }
                int hr = _items!.AddItems(fresh.Count, arr, out IntPtr results, out IntPtr errors);
                try
                {
                    if (hr < 0 && results == IntPtr.Zero)
                        throw new OpcDaUnavailableException("The OPC server refused AddItems: " + OpcDaText.HResult(hr));
                    // OPCITEMRESULT: hServer (4), vtCanonical (2), reserved (2), access rights (4), blob size (4), blob ptr (8 on x64 after pad).
                    int rsize = IntPtr.Size == 8 ? 24 : 20;
                    for (int i = 0; i < fresh.Count; i++)
                    {
                        int ierr = errors == IntPtr.Zero ? 0 : Marshal.ReadInt32(errors, i * 4);
                        if (ierr < 0 || results == IntPtr.Zero) _addErrors[fresh[i]] = ierr < 0 ? ierr : hr;
                        else
                        {
                            _handles[fresh[i]] = Marshal.ReadInt32(results, i * rsize);
                            IntPtr blob = Marshal.ReadIntPtr(results, i * rsize + (IntPtr.Size == 8 ? 16 : 16));
                            if (blob != IntPtr.Zero) OpcDaComConnector.NativeMethods.CoTaskMemFree(blob);
                        }
                    }
                }
                finally
                {
                    if (results != IntPtr.Zero) OpcDaComConnector.NativeMethods.CoTaskMemFree(results);
                    if (errors != IntPtr.Zero) OpcDaComConnector.NativeMethods.CoTaskMemFree(errors);
                }
            }
            finally
            {
                for (int i = 0; i < fresh.Count; i++)
                {
                    var d = Marshal.PtrToStructure<OPCITEMDEF>(arr + i * Marshal.SizeOf<OPCITEMDEF>());
                    _ = d; // strings were marshalled by StructureToPtr; free them
                    Marshal.DestroyStructure<OPCITEMDEF>(arr + i * Marshal.SizeOf<OPCITEMDEF>());
                }
                Marshal.FreeCoTaskMem(arr);
            }
        }
        return ids.Select(i => _handles.TryGetValue(i, out int h) ? h : 0).ToArray();
    }

    public IReadOnlyList<OpcDaItemValue> Read(IReadOnlyList<string> itemIds, OpcDaSource source)
    {
        lock (_gate)
        {
            var result = new OpcDaItemValue[itemIds.Count];
            int[] handles = AddItems(itemIds);
            var idx = new List<int>();
            for (int i = 0; i < itemIds.Count; i++)
            {
                if (handles[i] == 0)
                {
                    int e = _addErrors.TryGetValue(itemIds[i], out int ee) ? ee : unchecked((int)0x80004005);
                    result[i] = new OpcDaItemValue(itemIds[i], false, null, 0, DateTime.UtcNow, e, "not added: " + OpcDaText.HResult(e));
                }
                else idx.Add(i);
            }
            if (idx.Count == 0) return result;
            int[] hs = idx.Select(i => handles[i]).ToArray();
            int hr = _sync!.Read((int)source, hs.Length, hs, out IntPtr values, out IntPtr errors);
            try
            {
                if (values == IntPtr.Zero)
                {
                    foreach (int i in idx) result[i] = new OpcDaItemValue(itemIds[i], false, null, 0, DateTime.UtcNow, hr, "read failed: " + OpcDaText.HResult(hr));
                    return result;
                }
                // OPCITEMSTATE: hClient (4), FILETIME (8), wQuality (2), wReserved (2), VARIANT at offset 16 (aligned 8), 16 bytes; stride 32 on x64, 28 on x86 (VARIANT at 16, no tail pad).
                int stride = IntPtr.Size == 8 ? 32 : 32;
                for (int k = 0; k < idx.Count; k++)
                {
                    int i = idx[k];
                    int ierr = errors == IntPtr.Zero ? 0 : Marshal.ReadInt32(errors, k * 4);
                    IntPtr rec = values + k * stride;
                    short quality = Marshal.ReadInt16(rec, 12);
                    long ft = Marshal.ReadInt64(rec, 4);
                    DateTime ts = ft > 0 ? DateTime.FromFileTimeUtc(ft) : DateTime.UtcNow;
                    object? v = null;
                    if (ierr >= 0)
                    {
                        try { v = Marshal.GetObjectForNativeVariant(rec + 16); } catch { v = null; }
                    }
                    OpcDaComConnector.NativeMethods.VariantClear(rec + 16);
                    result[i] = ierr < 0
                        ? new OpcDaItemValue(itemIds[i], false, null, quality, ts, ierr, OpcDaText.HResult(ierr))
                        : new OpcDaItemValue(itemIds[i], true, v, quality, ts, ierr, "OK");
                }
            }
            finally
            {
                if (values != IntPtr.Zero) OpcDaComConnector.NativeMethods.CoTaskMemFree(values);
                if (errors != IntPtr.Zero) OpcDaComConnector.NativeMethods.CoTaskMemFree(errors);
            }
            return result;
        }
    }

    public IReadOnlyList<int> Write(IReadOnlyList<string> itemIds, IReadOnlyList<object> values)
    {
        lock (_gate)
        {
            int[] handles = AddItems(itemIds);
            var res = new int[itemIds.Count];
            var idx = new List<int>();
            for (int i = 0; i < itemIds.Count; i++)
            {
                if (handles[i] == 0) res[i] = _addErrors.TryGetValue(itemIds[i], out int ee) ? ee : unchecked((int)0x80004005);
                else idx.Add(i);
            }
            if (idx.Count == 0) return res;
            int[] hs = idx.Select(i => handles[i]).ToArray();
            object[] vs = idx.Select(i => values[i]).ToArray();
            int hr = _sync!.Write(hs.Length, hs, vs, out IntPtr errors);
            try
            {
                for (int k = 0; k < idx.Count; k++)
                    res[idx[k]] = errors == IntPtr.Zero ? hr : Marshal.ReadInt32(errors, k * 4);
            }
            finally { if (errors != IntPtr.Zero) OpcDaComConnector.NativeMethods.CoTaskMemFree(errors); }
            return res;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            try { if (_groupObj is not null) _server.RemoveGroup(_groupHandle, true); } catch { /* server already gone */ }
            try { if (_groupObj is not null) Marshal.FinalReleaseComObject(_groupObj); } catch { }
            try { Marshal.FinalReleaseComObject(_server); } catch { }
            _groupObj = null; _items = null; _sync = null;
        }
    }
}
