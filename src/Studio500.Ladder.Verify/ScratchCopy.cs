// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Verify scratch copies of sample files must be writable even when the sample folder is a read-only copy
// (File.Copy keeps the read-only mode bits). The sample itself is never touched.

namespace Studio500.Ladder.Verify;

internal static class ScratchCopy
{
    public static void Copy(string from, string to, bool overwrite = false)
    {
        File.Copy(from, to, overwrite);
        var a = File.GetAttributes(to);
        if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(to, a & ~FileAttributes.ReadOnly);
    }
}
