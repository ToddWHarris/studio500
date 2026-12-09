// Copyright (c) Bartlow Enterprises. All rights reserved.
// OPC DA client abstraction. The real implementation is OpcDaComSession (our own COM interop, Windows only, no new
// package). Tests use a fake IOpcDaConnector. Nothing here knows about RSLinx; RsLinxOpcReader adds the topic syntax.
namespace Studio500.Core.Plc.OpcDa;

/// <summary>OPC DA data source for a sync read. Device asks the server to read the PLC now; Cache returns its last poll.</summary>
public enum OpcDaSource { Cache = 1, Device = 2 }

/// <summary>One item value from a sync read. Value is the .NET form of the VARIANT (short, int, float, bool, short[] ...).</summary>
public sealed record OpcDaItemValue(string ItemId, bool Ok, object? Value, short Quality, DateTime TimestampUtc, int HResult, string Status)
{
    /// <summary>OPC DA quality bits 7..6: 11 = Good.</summary>
    public bool QualityGood => (Quality & 0xC0) == 0xC0;
}

/// <summary>Server status as reported by IOPCServer.GetStatus.</summary>
public sealed record OpcDaServerStatus(int State, string StateText, string Vendor, int Major, int Minor, int Build, int GroupCount);

/// <summary>A connected OPC DA server. Calls are synchronous COM calls; callers run them off the UI thread.</summary>
public interface IOpcDaSession : IDisposable
{
    string ProgId { get; }
    OpcDaServerStatus GetStatus();

    /// <summary>Hierarchical browse: child branch names at a path (path parts from the root; empty = root).</summary>
    IReadOnlyList<string> BrowseBranches(IReadOnlyList<string> path);

    /// <summary>Hierarchical browse: leaf item names at a path. Max limits how many are returned.</summary>
    IReadOnlyList<string> BrowseLeaves(IReadOnlyList<string> path, int max = 500);

    /// <summary>Adds (once) and reads items. Never throws for a bad item; the item comes back Ok=false with its HRESULT.</summary>
    IReadOnlyList<OpcDaItemValue> Read(IReadOnlyList<string> itemIds, OpcDaSource source);

    /// <summary>Writes values. Returns one HRESULT per item (0 = S_OK). Only RsLinxOpcReader.WriteAsync calls this, after policy.</summary>
    IReadOnlyList<int> Write(IReadOnlyList<string> itemIds, IReadOnlyList<object> values);
}

/// <summary>Creates sessions. Connect throws OpcDaUnavailableException with a plain reason when the server cannot be reached.</summary>
public interface IOpcDaConnector
{
    /// <summary>Null when OPC DA can be used on this computer at all, otherwise the plain reason (not Windows, ...).</summary>
    string? PlatformRefusal { get; }

    /// <summary>True when the ProgID is registered (no server is started by this check).</summary>
    bool IsRegistered(string progId);

    IOpcDaSession Connect(string progId);
}

public sealed class OpcDaUnavailableException : Exception
{
    public OpcDaUnavailableException(string message, Exception? inner = null) : base(message, inner) { }
}

public static class OpcDaText
{
    public static string State(int s) => s switch
    {
        1 => "RUNNING", 2 => "FAILED", 3 => "NOCONFIG", 4 => "SUSPENDED", 5 => "TEST", 6 => "COMM_FAULT", _ => "state " + s,
    };

    /// <summary>Common OPC DA HRESULTs (OPC DA 2.05a spec, opcerror.h) and a few COM ones, in plain words.</summary>
    public static string HResult(int hr) => unchecked((uint)hr) switch
    {
        0x00000000 => "OK",
        0xC0040007 => "unknown item ID (OPC_E_UNKNOWNITEMID): the topic or address is not known to the server",
        0xC0040008 => "invalid item ID (OPC_E_INVALIDITEMID): the item text is not valid syntax",
        0xC0040004 => "bad data type (OPC_E_BADTYPE)",
        0xC0040006 => "item is not writable (OPC_E_BADRIGHTS)",
        0xC0040001 => "invalid handle (OPC_E_INVALIDHANDLE)",
        0xC004000A => "unknown path (OPC_E_UNKNOWNPATH)",
        0xC004000B => "value out of range (OPC_E_RANGE)",
        0x80040112 => "server refused to start: not licensed (CLASS_E_NOTLICENSED)",
        0x80040154 => "class not registered (REGDB_E_CLASSNOTREG)",
        0x800401F3 => "ProgID not registered (CO_E_CLASSSTRING)",
        0x80070005 => "access denied (E_ACCESSDENIED): DCOM or user rights",
        0x80080005 => "server start failed (CO_E_SERVER_EXEC_FAILURE)",
        0x800706BA => "RPC server unavailable: the OPC server process is not running or was closed",
        0x80004005 => "unspecified failure (E_FAIL)",
        0x80070057 => "invalid argument (E_INVALIDARG)",
        0x80004002 => "interface not supported (E_NOINTERFACE): the OPC proxy/stub may not be registered for this bitness",
        _ => "HRESULT 0x" + unchecked((uint)hr).ToString("X8"),
    };
}
