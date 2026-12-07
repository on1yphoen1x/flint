using System;

namespace Flint.Core;

public static class FullscreenWatcher
{
    /// True when a game or video fills the monitor the island is on.
    public static bool IsFullscreenOn(IntPtr islandMonitor, IntPtr islandWindow)
    {
        if (NativeMethods.SHQueryUserNotificationState(out var state) == 0 &&
            state is NativeMethods.UserNotificationState.RunningD3DFullScreen or NativeMethods.UserNotificationState.PresentationMode)
            return true;

        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero || foreground == islandWindow ||
            foreground == NativeMethods.GetShellWindow() || foreground == NativeMethods.GetDesktopWindow())
            return false;

        var className = NativeMethods.ClassNameOf(foreground);
        if (className is "WorkerW" or "Progman" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
            return false;

        var monitor = NativeMethods.MonitorFromWindow(foreground, NativeMethods.MonitorDefaultToNearest);
        if (monitor != islandMonitor)
            return false;

        var info = new NativeMethods.MonitorInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MonitorInfo>() };
        if (!NativeMethods.GetMonitorInfo(monitor, ref info) || !NativeMethods.GetWindowRect(foreground, out var rect))
            return false;

        return rect.Left <= info.Monitor.Left && rect.Top <= info.Monitor.Top &&
               rect.Right >= info.Monitor.Right && rect.Bottom >= info.Monitor.Bottom;
    }
}
