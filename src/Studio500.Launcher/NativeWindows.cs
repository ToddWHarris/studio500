// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Best-effort raise of an existing window by PID on Windows. Not used on Linux.
using System.Runtime.InteropServices;

namespace Studio500.Launcher;

static class NativeWindows
{
    public static bool Activate(int pid)
    {
        if (!OperatingSystem.IsWindows()) return false;
        nint found = 0;
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out var windowPid);
            if (windowPid == (uint)pid && IsWindowVisible(h))
            {
                found = h;
                return false;
            }
            return true;
        }, 0);
        if (found == 0) return false;
        ShowWindow(found, 9); // SW_RESTORE
        return SetForegroundWindow(found);
    }

    delegate bool EnumProc(nint hWnd, nint lParam);

    [DllImport("user32.dll")]
    static extern bool EnumWindows(EnumProc lpEnumFunc, nint lParam);

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(nint hWnd);

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    static extern bool ShowWindow(nint hWnd, int nCmdShow);
}
