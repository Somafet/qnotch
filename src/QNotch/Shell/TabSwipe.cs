using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using QNotch.Interop;
using QNotch.Modules;

namespace QNotch.Shell;

/// <summary>
/// One wheel gesture, read from Windows' wheel messages (spec/panel-tabs.md, Input). Windows sends the two axes as separate messages and no
/// gesture phases: the axis is decided once there is enough travel to tell, and a pause ends the gesture. Pure, so the Windows tests drive it.
/// </summary>
internal sealed class SwipeGesture
{
    /// <summary>Horizontal wheel units that switch tabs: one notch, so one click of a tilt wheel is enough.</summary>
    internal const int Threshold = 120;
    /// <summary>This long without input ends the gesture.</summary>
    internal const int GapMs = 200;
    /// <summary>Travel on both axes together that decides the axis, about 5 DIPs of scrolling. Any wheel notch is past it.</summary>
    internal const int AxisTravel = 12;

    internal enum Axes { Undecided, Sideways, Vertical }

    int _h, _v, _taken, _last;
    bool _started, _turned;

    internal Axes Axis { get; private set; }

    /// <summary>Input at <paramref name="time"/> (message time, ms) starts a new gesture.</summary>
    internal bool IsOver(int time) => !_started || unchecked(time - _last) >= GapMs;

    internal void Start(int time)
    {
        _h = _v = _taken = 0;
        _turned = false;
        _started = true;
        _last = time;
        Axis = Axes.Undecided;
    }

    /// <summary>One wheel message. <paramref name="otherWaits"/>: the other axis has a message in the queue already, so the axis waits for it.</summary>
    internal void Add(bool sideways, int delta, int time, bool otherWaits = false)
    {
        if (IsOver(time)) Start(time);
        // Once a gesture is sideways only horizontal input keeps it going, so vertical scrolling right after a swipe soon works again.
        if (sideways || Axis != Axes.Sideways) _last = time;
        if (sideways) _h += delta; else _v += delta;
        if (Axis == Axes.Undecided && !otherWaits && Math.Abs(_h) + Math.Abs(_v) >= AxisTravel) Decide();
    }

    /// <summary>Settles the axis from the travel so far: sideways when it is at least twice the vertical travel.</summary>
    internal void Decide() => Axis = Math.Abs(_h) >= 2 * Math.Abs(_v) ? Axes.Sideways : Axes.Vertical;

    /// <summary>1 (toward the right end) or -1 the one time a sideways gesture passes the threshold, else 0.</summary>
    internal int Turn()
    {
        if (_turned || Axis != Axes.Sideways || Math.Abs(_h) < Threshold) return 0;
        _turned = true;
        return Math.Sign(_h);
    }

    /// <summary>The horizontal travel since the last call, for a view that scrolls with the gesture.</summary>
    internal int Take()
    {
        var travel = _h - _taken;
        _taken = _h;
        return travel;
    }

    /// <summary>The tab beside <paramref name="active"/> in the strip as shown, or null past either end.</summary>
    internal static string? Neighbour(IReadOnlyList<string> shown, string active, int step)
    {
        for (var i = 0; i < shown.Count; i++)
            if (shown[i] == active) return i + step >= 0 && i + step < shown.Count ? shown[i + step] : null;
        return null;
    }
}

/// <summary>
/// Swipe between tabs (spec/panel-tabs.md): a sideways gesture over the open panel selects the neighbouring tab, or scrolls the
/// <see cref="ISidewaysScroll"/> view it started over. WPF has no horizontal wheel event, so this is a message hook. It runs before WPF's own
/// input hook: vertical messages are kept back while the axis is open, then replayed (a vertical gesture) or dropped (the drift of a swipe).
/// Nothing runs without wheel input.
/// </summary>
internal sealed partial class TabSwipe(NotchWindow window, ShellController shell)
{
    internal const int WM_MOUSEWHEEL = 0x20A, WM_MOUSEHWHEEL = 0x20E;
    const int MK_ANYBUTTON = 0x1 | 0x2 | 0x10 | 0x20 | 0x40; // left, right, middle, X1, X2

    readonly SwipeGesture _gesture = new();
    readonly List<(nint W, nint L)> _held = [];
    ISidewaysScroll? _view;
    bool _ignored, _replaying;
    DispatcherTimer? _end;

    internal nint Hook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg is not (WM_MOUSEWHEEL or WM_MOUSEHWHEEL) || _replaying) return 0;
        var sideways = msg == WM_MOUSEHWHEEL;
        var time = GetMessageTime();
        // Over the collapsed pill only sideways gestures count, and only so the rest of one is ignored if the panel opens meanwhile.
        if (!sideways && shell.Mode != ShellMode.Expanded && (_gesture.IsOver(time) || _gesture.Axis != SwipeGesture.Axes.Sideways)) return 0;
        var at = new Point((short)(long)lParam, (short)((long)lParam >> 16)); // screen pixels
        if (!IsOverSurface(at)) return 0;
        if (_gesture.IsOver(time))
        {
            Flush();
            _gesture.Start(time);
            _ignored = false;
            _view = ViewAt(at);
        }
        _ignored |= IsBlocked((int)(long)wParam & MK_ANYBUTTON);
        var other = (uint)(sideways ? WM_MOUSEWHEEL : WM_MOUSEHWHEEL);
        _gesture.Add(sideways, (short)((long)wParam >> 16), time, _gesture.Axis == SwipeGesture.Axes.Undecided && PeekMessage(out _, hwnd, other, other, 0));
        switch (_gesture.Axis)
        {
            case SwipeGesture.Axes.Undecided:
                if (!sideways) Hold(wParam, lParam);
                handled = true;
                break;
            case SwipeGesture.Axes.Vertical:
                Release();
                handled = sideways;
                break;
            default:
                _end?.Stop();
                _held.Clear();
                handled = true;
                if (_ignored) break;
                if (_view is { } view) view.ScrollSideways(_gesture.Take());
                else if (_gesture.Turn() is not 0 and var step) shell.SwipeTab(step);
                break;
        }
        return 0;
    }

    /// <summary>The panel ignores the gesture: closed or the game bar, edit mode, the drop screen, a mouse button held, or the mouse captured
    /// (a menu opened from the panel, which a click on a tab would close first).</summary>
    bool IsBlocked(int buttons) =>
        shell.Mode != ShellMode.Expanded || shell.IsEditMode || shell.DropView is { IsShown: true } || buttons != 0 || Mouse.Captured is not null;

    bool IsOverSurface(Point screen)
    {
        var p = window.Surface.PointFromScreen(screen);
        return p.X >= 0 && p.Y >= 0 && p.X < window.Surface.ActualWidth && p.Y < window.Surface.ActualHeight;
    }

    /// <summary>The view under the pointer with more content sideways than fits.</summary>
    ISidewaysScroll? ViewAt(Point screen)
    {
        for (var o = window.InputHitTest(window.PointFromScreen(screen)) as DependencyObject; o is not null; o = o is Visual ? VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o))
            if (o is ISidewaysScroll { OverflowsSideways: true } view) return view;
        return null;
    }

    // ---------- vertical messages kept back until the axis is known ----------

    void Hold(nint wParam, nint lParam)
    {
        _held.Add((wParam, lParam));
        if (_end is null)
        {
            _end = new DispatcherTimer(DispatcherPriority.Input, window.Dispatcher) { Interval = TimeSpan.FromMilliseconds(SwipeGesture.GapMs) };
            _end.Tick += (_, _) => Flush();
        }
        _end.Stop();
        _end.Start(); // one shot: Flush stops it
    }

    /// <summary>The gesture ended before its axis was clear (a nudge): what there is decides.</summary>
    void Flush()
    {
        _end?.Stop();
        if (_held.Count == 0) return;
        _gesture.Decide();
        if (_gesture.Axis == SwipeGesture.Axes.Vertical) Release(); else _held.Clear();
    }

    /// <summary>The gesture scrolls: the content gets the kept messages as Windows sent them.</summary>
    void Release()
    {
        _end?.Stop();
        if (_held.Count == 0) return;
        var held = _held.ToArray();
        _held.Clear();
        _replaying = true;
        try { foreach (var (w, l) in held) SendMessage(window.Hwnd, WM_MOUSEWHEEL, w, l); }
        finally { _replaying = false; }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MSG { public nint Hwnd; public uint Message; public nint W, L; public uint Time; public POINT Point; public uint Private; }

    [LibraryImport("user32.dll")] private static partial int GetMessageTime();
    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")] private static partial nint SendMessage(nint hwnd, uint msg, nint wParam, nint lParam);
    [LibraryImport("user32.dll", EntryPoint = "PeekMessageW")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PeekMessage(out MSG msg, nint hwnd, uint min, uint max, uint remove);
}
