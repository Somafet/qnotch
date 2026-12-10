using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using QNotch.Interop;

namespace QNotch.Shell.GameMode;

/// <summary>Win32 pieces only Game mode needs (kept out of the shared Native class).</summary>
internal static unsafe partial class GameModeNative
{
    public const long WS_CAPTION = 0xC00000;
    public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000, MONITOR_DEFAULTTONEAREST = 2;

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool IsIconic(nint hwnd);
    [LibraryImport("kernel32.dll")] public static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool CloseHandle(nint handle);
    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool QueryFullProcessImageName(nint process, uint flags, char* buffer, ref uint size);

    // A plain timer: a DispatcherTimer tick costs several times as much.
    [LibraryImport("user32.dll")] public static partial nint SetTimer(nint hwnd, nint id, uint ms, delegate* unmanaged<nint, uint, nint, uint, void> proc);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool KillTimer(nint hwnd, nint id);

    /// <summary>Executable file name of the process owning <paramref name="hwnd"/> ("game.exe"), or "" when it cannot be opened (elevated or protected).</summary>
    public static string ProcessNameOf(nint hwnd, out uint pid)
    {
        Native.GetWindowThreadProcessId(hwnd, out pid);
        if (pid == 0) return "";
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == 0) return "";
        try
        {
            var buf = stackalloc char[520];
            uint size = 520;
            return QueryFullProcessImageName(h, 0, buf, ref size) ? Path.GetFileName(new string(buf, 0, (int)size)) : "";
        }
        finally { CloseHandle(h); }
    }

    /// <summary>Gathers the classifier input for a window. Cheap: a handful of Win32 calls, only ever run on foreground or size change.</summary>
    public static WindowFacts Probe(nint hwnd, nint selfHwnd, nint notchMonitor)
    {
        var process = ProcessNameOf(hwnd, out var pid);
        Native.GetWindowRect(hwnd, out var rect);
        var mon = Native.MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        var mi = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        Native.GetMonitorInfo(mon, ref mi);
        Native.SHQueryUserNotificationState(out var notify);
        var style = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_STYLE);
        return new WindowFacts(Native.ClassNameOf(hwnd), process, hwnd == selfHwnd || pid == (uint)Environment.ProcessId,
            Native.IsWindowVisible(hwnd), IsIconic(hwnd), (style & WS_CAPTION) == WS_CAPTION, rect, mi.rcMonitor, notify, notchMonitor == 0 || mon == notchMonitor);
    }
}
