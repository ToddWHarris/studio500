namespace Studio500Emulator.MachineSim;

/// <summary>
/// What PcccHandler needs from a PCCC extension: first look at every request, and the shared I/O image (force tables).
/// Implemented by DownloadController (the 1763 path) and Controller1400 (the 1766 path, Emulator 1.4.0).
/// TryHandle returns a reply, or null to let PcccHandler handle the request as before.
/// </summary>
public interface IPcccController
{
    byte[]? TryHandle(ReadOnlySpan<byte> req, ushort tns);
    IoImage Io { get; }
}
