using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using QNotch.Interop;

namespace QNotch.Shell.GameMode;

/// <summary>Win32 pieces only Game mode needs (kept out of the shared Native class).</summary>
internal static unsafe partial class GameModeNative
{
    public const long WS_CAPTION = 0xC00000;
    public const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B, PROCESS_QUERY_LIMITED_INFORMATION = 0x1000, MONITOR_DEFAULTTONEAREST = 2;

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

/// <summary>
/// EVENT_OBJECT_LOCATIONCHANGE scoped to the foreground process, for "the game switched to fullscreen after launch" (the shell's
/// foreground hook does not report size changes). Out of context, static callbacks like ForegroundWatcher. Windows cannot scope the hook to
/// one window, and moving the mouse over the app raises over a hundred cursor events a second, each a wake-up of the UI thread. So any
/// event that is not about the window pauses the hook for <see cref="PauseMs"/>; the window's rectangle tells afterwards whether it moved.
/// </summary>
internal sealed unsafe class SizeWatcher : IDisposable
{
    public const int PauseMs = 200;
    static SizeWatcher? _instance;
    nint _hook, _hwnd, _timer;
    uint _pid;
    RECT _rect;

    /// <summary>The window moved or changed size, and how long ago that may have been, in ms.</summary>
    public event Action<int>? Changed;

    /// <summary>Watch one window's size and position (null hwnd or an unopenable process stops watching).</summary>
    public void Watch(nint hwnd)
    {
        if (hwnd == _hwnd && (_hook != 0 || _timer != 0)) return;
        Stop();
        if (hwnd == 0) return;
        Native.GetWindowThreadProcessId(hwnd, out _pid);
        if (_pid == 0) return;
        _instance = this;
        _hwnd = hwnd;
        Native.GetWindowRect(hwnd, out _rect);
        Hook();
    }

    public void Stop()
    {
        Unhook();
        if (_timer != 0) GameModeNative.KillTimer(0, _timer);
        _timer = 0; _hwnd = 0;
    }

    void Hook() => _hook = Native.SetWinEventHook(GameModeNative.EVENT_OBJECT_LOCATIONCHANGE, GameModeNative.EVENT_OBJECT_LOCATIONCHANGE, 0, &Callback, _pid, 0, Native.WINEVENT_OUTOFCONTEXT);

    void Unhook()
    {
        if (_hook != 0) Native.UnhookWinEvent(_hook);
        _hook = 0;
    }

    void Report(int ago)
    {
        Native.GetWindowRect(_hwnd, out _rect);
        Changed?.Invoke(ago);
    }

    [UnmanagedCallersOnly]
    static void Callback(nint hook, uint evt, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        try
        {
            if (_instance is not { } s || s._hook == 0) return;
            // idObject 0 is OBJID_WINDOW: anything else is a caret or cursor move, or another window of the same process.
            if (idObject == 0 && hwnd == s._hwnd) { s.Report(0); return; }
            s.Unhook();
            s._timer = GameModeNative.SetTimer(0, 0, PauseMs, &Resume);
        }
        catch { /* never throw into native code */ }
    }

    [UnmanagedCallersOnly]
    static void Resume(nint hwnd, uint msg, nint id, uint time)
    {
        try
        {
            GameModeNative.KillTimer(0, id);
            if (_instance is not { } s || s._timer != id) return;
            s._timer = 0;
            s.Hook();
            if (Native.GetWindowRect(s._hwnd, out var r) && !r.Equals(s._rect)) s.Report(PauseMs);
        }
        catch { /* never throw into native code */ }
    }

    public void Dispose() => Stop();
}
