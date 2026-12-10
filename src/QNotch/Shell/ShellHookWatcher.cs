using System.Runtime.InteropServices;
using QNotch.Core;
using QNotch.Interop;

namespace QNotch.Shell;

/// <summary>
/// The shell hook (RegisterShellHookWindow) on a message-only window of the UI thread. Windows posts it a message when a top-level window
/// changes its title (HSHELL_REDRAW), moves to another display (HSHELL_MONITORCHANGED) or starts or stops covering its display
/// (0x35 and 0x36, the fullscreen enter and exit the taskbar hides for), and on the few window creations and activations. A busy app
/// therefore costs nothing here, unlike a location hook on its process, which every caret, cursor or accessibility event of that app
/// wakes. Started on first use; the events fire on the UI thread.
/// </summary>
internal sealed unsafe partial class ShellHookWatcher : IDisposable
{
    const int HSHELL_REDRAW = 6, HSHELL_MONITORCHANGED = 16, HSHELL_FULLSCREENENTER = 0x35, HSHELL_FULLSCREENEXIT = 0x36;
    static readonly nint HWND_MESSAGE = -3;
    static ShellHookWatcher? _instance;
    static uint _message;
    nint _hwnd;

    /// <summary>A top-level window's title (or icon) changed.</summary>
    public event Action<nint>? Redrawn;
    /// <summary>A top-level window started or stopped covering its display, or moved to another display.</summary>
    public event Action<nint>? Placement;

    public void Start()
    {
        if (_hwnd != 0) return;
        _instance = this;
        try
        {
            _message = Native.RegisterWindowMessage("SHELLHOOK");
            var name = "QNotchShellHook";
            fixed (char* cls = name)
            {
                var wc = new WNDCLASSEXW { cbSize = (uint)sizeof(WNDCLASSEXW), lpfnWndProc = &WndProc, hInstance = GetModuleHandleW(null), lpszClassName = cls };
                RegisterClassExW(&wc); // fails harmlessly when already registered
                _hwnd = CreateWindowExW(0, cls, null, 0, 0, 0, 0, 0, HWND_MESSAGE, 0, wc.hInstance, 0);
            }
            if (_hwnd == 0 || !RegisterShellHookWindow(_hwnd)) Log.Warn("Shell hook unavailable: fullscreen and title changes of the window in front go unnoticed until the next switch");
        }
        catch (Exception ex) { Log.Warn("Shell hook failed", ex); }
    }

    [UnmanagedCallersOnly]
    static nint WndProc(nint hwnd, uint msg, nint w, nint l)
    {
        if (msg == _message && _message != 0)
        {
            try
            {
                switch ((int)w)
                {
                    case HSHELL_REDRAW: _instance?.Redrawn?.Invoke(l); break;
                    case HSHELL_MONITORCHANGED or HSHELL_FULLSCREENENTER or HSHELL_FULLSCREENEXIT: _instance?.Placement?.Invoke(l); break;
                }
            }
            catch { /* never throw into native code */ }
            return 0;
        }
        return DefWindowProcW(hwnd, msg, w, l);
    }

    public void Dispose()
    {
        if (_hwnd == 0) return;
        DeregisterShellHookWindow(_hwnd);
        DestroyWindow(_hwnd);
        _hwnd = 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WNDCLASSEXW
    {
        public uint cbSize, style;
        public delegate* unmanaged<nint, uint, nint, nint, nint> lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public nint hInstance, hIcon, hCursor, hbrBackground;
        public char* lpszMenuName, lpszClassName;
        public nint hIconSm;
    }

    [LibraryImport("user32.dll")] private static partial ushort RegisterClassExW(WNDCLASSEXW* wc);
    [LibraryImport("user32.dll")] private static partial nint CreateWindowExW(uint exStyle, char* cls, char* name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [LibraryImport("user32.dll")] private static partial nint DefWindowProcW(nint hwnd, uint msg, nint w, nint l);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyWindow(nint hwnd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool RegisterShellHookWindow(nint hwnd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeregisterShellHookWindow(nint hwnd);
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial nint GetModuleHandleW(string? name);
}
