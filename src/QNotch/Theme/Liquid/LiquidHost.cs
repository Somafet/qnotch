using System.Runtime.InteropServices;
using QNotch.Interop;
using QNotch.Shell;

namespace QNotch.Theme.Liquid;

/// <summary>
/// The window the liquid glass is shown in (spec/themes.md, Liquid glass (Windows)): a native window with no drawing of its own
/// (<c>WS_EX_NOREDIRECTIONBITMAP</c>), straight under the notch window, on the notch window's rectangle. The notch window is a per-pixel-alpha layered
/// window, which has no place for a swap chain under what WPF draws, so the glass never goes on that window.
/// <list type="bullet">
/// <item>Z-order: the notch window is owned by this one (set by the notch, through WPF), so Windows keeps the notch above it; whenever the notch
/// moves in z-order, <see cref="Follow"/> puts this window straight back under it.</item>
/// <item>Never in the way: click-through (layered and transparent, and <c>HTTRANSPARENT</c>), never activated, no taskbar or task switcher entry,
/// topmost, left out of screen capture with the notch (<see cref="CaptureExclusion"/>), cloaked with it.</item>
/// <item>Shown only while it has a picture and the notch window is visible.</item>
/// </list>
/// Nothing here runs unless the notch window moves, changes size, z-order or visibility, or the glass is turned on or off.
/// </summary>
internal sealed unsafe partial class LiquidHost : IDisposable
{
    public const string ClassName = "QNotch.LiquidGlass";

    internal const long WS_EX_NOREDIRECTIONBITMAP = 0x00200000;
    /// <summary>Its extended style: no drawing of its own, click-through, never activated, out of the task switcher, topmost.</summary>
    internal const long ExStyle = WS_EX_NOREDIRECTIONBITMAP | Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE
                                  | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST;
    const uint WS_POPUP = 0x80000000, LWA_ALPHA = 0x2, SWP_HIDEWINDOW = 0x80;
    internal const int GW_HWNDNEXT = 2, GW_OWNER = 4, GWLP_HWNDPARENT = -8;
    internal const uint WM_NCHITTEST = 0x84, WM_MOUSEACTIVATE = 0x21;
    const uint WM_DPICHANGED = 0x2E0, WM_ERASEBKGND = 0x14;
    internal const nint HTTRANSPARENT = -1, MA_NOACTIVATE = 3;

    static ushort _class;

    readonly nint _above;
    readonly nint _formerOwner;
    bool _wanted, _following;

    public nint Hwnd { get; private set; }
    /// <summary>The glass has a picture: shown whenever the notch window is visible.</summary>
    public bool Wanted { get => _wanted; set { _wanted = value; Follow(); } }

    /// <summary>Creates the window, hidden, on <paramref name="above"/>'s rectangle and under it. Throws when it cannot be made.</summary>
    /// <param name="above">The notch window: the one this window stays under.</param>
    public LiquidHost(nint above)
    {
        _above = above;
        _formerOwner = GetWindow(above, GW_OWNER);
        Register();
        Native.GetWindowRect(above, out var r);
        fixed (char* cls = ClassName)
        fixed (char* title = "QNotch liquid glass")
            Hwnd = CreateWindowExW((uint)ExStyle, cls, title, WS_POPUP, r.Left, r.Top, r.Width, r.Height, 0, 0, GetModuleHandleW(null), 0);
        if (Hwnd == 0) throw new InvalidOperationException($"The liquid glass window could not be created ({Marshal.GetLastPInvokeError()})");
        try
        {
            // A layered window shows only once it has its attributes. Fully opaque: it shows only what the swap chain holds.
            if (!SetLayeredWindowAttributes(Hwnd, 0, 255, LWA_ALPHA)) throw new InvalidOperationException($"SetLayeredWindowAttributes failed ({Marshal.GetLastPInvokeError()})");
            CaptureExclusion.Follow(Hwnd); // before it is ever shown
            Follow();
        }
        catch
        {
            CaptureExclusion.Unfollow(Hwnd);
            DestroyWindow(Hwnd);
            Hwnd = 0;
            throw;
        }
    }

    /// <summary>Puts the window on the notch window's rectangle, straight under it, shown while <see cref="Wanted"/> and the notch window is visible.
    /// Changes nothing when it is already there.</summary>
    public void Follow()
    {
        if (Hwnd == 0 || _following) return;
        _following = true;
        try
        {
            var show = _wanted && Native.IsWindowVisible(_above);
            Native.GetWindowRect(_above, out var r);
            Native.GetWindowRect(Hwnd, out var mine);
            if (Native.IsWindowVisible(Hwnd) == show && Same(r, mine) && GetWindow(_above, GW_HWNDNEXT) == Hwnd) return;
            Native.SetWindowPos(Hwnd, _above, r.Left, r.Top, r.Width, r.Height,
                Native.SWP_NOACTIVATE | (show ? Native.SWP_SHOWWINDOW : SWP_HIDEWINDOW));
        }
        finally { _following = false; }
    }

    /// <summary>Cloaked with the notch window: out of sight, as it is.</summary>
    public void Cloak(bool on) { if (Hwnd != 0) Native.Cloak(Hwnd, on); }

    /// <summary>Hands the notch window back to the owner it had: an owner's destruction would take the notch window with it.</summary>
    public void Release()
    {
        if (Hwnd != 0 && GetWindow(_above, GW_OWNER) == Hwnd) Native.SetWindowLongPtr(_above, GWLP_HWNDPARENT, _formerOwner);
    }

    public void Dispose()
    {
        if (Hwnd == 0) return;
        Release();
        CaptureExclusion.Unfollow(Hwnd);
        DestroyWindow(Hwnd);
        Hwnd = 0;
    }

    static bool Same(RECT a, RECT b) => a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;

    static void Register()
    {
        if (_class != 0) return;
        fixed (char* name = ClassName)
        {
            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint>)&WndProc,
                hInstance = GetModuleHandleW(null),
                lpszClassName = name,
            };
            _class = RegisterClassExW(&wc);
            if (_class == 0 && Marshal.GetLastPInvokeError() != 1410 /* ERROR_CLASS_ALREADY_EXISTS */)
                throw new InvalidOperationException($"The liquid glass window class could not be registered ({Marshal.GetLastPInvokeError()})");
            if (_class == 0) _class = 1;
        }
    }

    /// <summary>Clicks pass through, it is never activated, and a new display scale keeps the rectangle <see cref="Follow"/> gives it.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    static nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam) => msg switch
    {
        WM_NCHITTEST => HTTRANSPARENT,
        WM_MOUSEACTIVATE => MA_NOACTIVATE,
        WM_DPICHANGED => 0,
        WM_ERASEBKGND => 1,
        _ => DefWindowProcW(hwnd, msg, wParam, lParam),
    };

    [StructLayout(LayoutKind.Sequential)]
    struct WNDCLASSEXW
    {
        public uint cbSize, style;
        public nint lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public nint hInstance, hIcon, hCursor, hbrBackground;
        public char* lpszMenuName, lpszClassName;
        public nint hIconSm;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial ushort RegisterClassExW(WNDCLASSEXW* wc);
    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint CreateWindowExW(uint exStyle, char* className, char* windowName, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint hwnd);
    [LibraryImport("user32.dll")]
    private static partial nint DefWindowProcW(nint hwnd, uint msg, nint wParam, nint lParam);
    [LibraryImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetLayeredWindowAttributes(nint hwnd, uint key, byte alpha, uint flags);
    [LibraryImport("user32.dll")]
    internal static partial nint GetWindow(nint hwnd, int cmd);
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandleW(string? name);
}
