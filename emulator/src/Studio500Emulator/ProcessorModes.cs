using Studio500.Ladder;

namespace Studio500Emulator;

/// <summary>
/// S:1/0 to S:1/4 controller mode codes, shared by the faceplate, DF1 0F 80, and the scan/output paths.
/// Sources: 1763-RM001D p. 468-469 (table at lines 26491-26501 of the txt extract),
/// 1766-RM001J June 2023 (txt lines 25779-25794), 1763-UM001G Table 21, 1766-UM001P Table 13 p. 93.
/// RSLogix 500 help names: RSLX500 199473 / 199499 ("Remote Test Continuous", "Remote Test Single Scan")
/// and 215781 ("Test Single Scan", "Test Continuous" via the Test Single dialog).
/// </summary>
public static class ProcessorModes
{
    public const int RemoteDownload = 0x00;
    public const int RemoteProgram = 0x01;
    public const int RemoteSuspend = 0x03;
    public const int RemoteRun = 0x06;
    public const int RemoteTestContinuous = 0x07;
    public const int RemoteTestSingleScan = 0x08;
    public const int Download = 0x10;
    public const int Program = 0x11;
    public const int Suspend = 0x1B;
    public const int Run = 0x1E;

    // 1770-6.5.16 October 1996 p. 7-5, SLC 500 change mode (CMD 0F FNC 80).
    public const byte DfiProgram = 0x01;
    public const byte DfiRun = 0x06;
    public const byte DfiTestContinuous = 0x07;
    public const byte DfiTestSingleScan = 0x08;
    /// <summary>TEST-Debug Single Step. 1770-6.5.16 p. 7-5: "SLC 500 and SLC 5/01 processors do not support 09 mode."
    /// 1763-RM001D / 1766-RM001J S:1 tables do not list mode 9 for MicroLogix.</summary>
    public const byte DfiTestSingleStep = 0x09;

    /// <summary>
    /// Modes that scan continuously. Mode 8 is an executing mode
    /// (1766-UM001P: "Executing mode includes Run, Remote Run, Test Continuous Scan, and Test Single Scan")
    /// but does not free-run: a single scan is triggered separately (RSLogix help 215781 "Go Single Scan").
    /// </summary>
    public static bool ContinuousScan(int low) => low is RemoteRun or Run or RemoteTestContinuous;

    public static bool IsTest(int low) => low is RemoteTestContinuous or RemoteTestSingleScan;

    public static bool IsSingleScan(int low) => low == RemoteTestSingleScan;

    /// <summary>
    /// S:1/4 clear means a Remote mode (0, 1, 3, 6, 7, 8). 1766-UM001P Table 13 p. 93 and
    /// 1763-UM001G Table 21: Remote Test Continuous and Remote Test Single Scan are possible
    /// only when the mode switch is at REMOTE.
    /// </summary>
    public static bool IsRemote(int low) => (low & 0x10) == 0;

    public static string Name(int low)
        => StatusFile.Modes.TryGetValue(low, out var m) ? m : ("mode " + low);
}
