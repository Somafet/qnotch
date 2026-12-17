using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using QNotch.Core;
using QNotch.Interop;
using QNotch.Shell.GameMode;

namespace QNotch.Shell;

/// <summary>
/// Making room for tabs (spec/notch-position.md). Asks the windows under the pill what lies along its middle line, one WM_NCHITTEST
/// every 8 DIPs to whichever window is on top at that point: a title bar and borders are empty, tabs, buttons and content are taken. The
/// pill then stays at its own spot, slides into the nearest empty stretch (<see cref="NotchNudge.MakeRoom"/>) or tucks into a line
/// (<see cref="NotchWindow.SetTucked"/>). Nothing runs while idle: it checks on foreground change, on the window in front moving or
/// changing its title (<see cref="TitleBarWatcher"/>), when the pointer comes onto the pill and when the pill changes width or spot. The
/// work runs on the thread pool, so a busy app never holds the UI thread, and an app that does not answer within 100 ms leaves the pill
/// as it is. An answer that would move the pill is confirmed by a second check at least 150 ms later: an app redrawing its title bar as
/// it gains or loses focus can for a moment report all of it as taken (Firefox does).
/// With Shrink to a thin line on, the pill is tucked all the time instead, at its own spot, and nothing is checked or watched.
/// </summary>
internal sealed class TitleBarRoom : IDisposable
{
    const double StepDip = 8;
    const int SettleMs = 250, LateMs = 750, DeadlineMs = 250;
    const int ERROR_ACCESS_DENIED = 5;

    readonly NotchWindow _w;
    readonly ShellController _shell;
    readonly NotchNudge _nudge;
    readonly GeneralSettings _gs;
    readonly TitleBarWatcher _watch;
    readonly DispatcherTimer _settle, _late, _confirm;
    nint _front;
    int _seq, _retries, _confirms;
    long _pendingAt;
    bool _started, _game, _running, _again;
    Samples? _last;
    // Where the pill was last placed (null: not yet on this display), and a different place one answer asked for, waiting for a second.
    RoomChoice? _applied, _pending;
    double? _placedOwn; // the own spot the pill was last placed from: an app switch with Each app has its own changes it
    string _said = "";

    sealed record Samples(bool[] Empty, double First, RECT Bounds);
    sealed record Answer(bool[]? Empty, string Busy);
    readonly record struct Layer(nint Hwnd, RECT Rect, bool Counts);

    public TitleBarRoom(NotchWindow w, ShellController shell, NotchNudge nudge, GeneralSettings gs, ForegroundWatcher foreground)
    {
        _w = w; _shell = shell; _nudge = nudge; _gs = gs;
        _watch = new TitleBarWatcher(shell.ShellHook);
        _settle = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(SettleMs) };
        // A tab strip keeps animating for a moment after the title changes (tabs slide in and narrow): check once it settles, and once more
        // a second after the change.
        _late = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(LateMs) };
        _settle.Tick += (_, _) => { Check(); _late.Start(); };
        _late.Tick += (_, _) => { _late.Stop(); Check(); };
        _confirm = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(NotchPlacement.ConfirmMs) };
        _confirm.Tick += (_, _) => { _confirm.Stop(); Check(); };
        _watch.Changed += () => { _late.Stop(); _settle.Stop(); _settle.Start(); };
        foreground.Changed += OnForeground;
        _w.HoverEntered += () => { if (Active && _shell.Mode == ShellMode.Collapsed) Check(); };
        _w.PillResized += Decide;
        _w.MonitorChanged += () =>
        {
            _applied = _pending = null; // nothing placed on this display yet: its first answer applies at once
            _confirm.Stop();
            if (_started && Wanted) Follow(_front);
        };
        _nudge.SpotChanged += Check;
        _nudge.RoomFollows = () => Active;
        _shell.ModeChanged += m =>
        {
            var game = m == ShellMode.GameBar;
            if (game != _game)
            {
                _game = game;
                if (game) { Clear(); return; }
            }
            if (m == ShellMode.Collapsed) Check(); // the open panel never moves: what changed meanwhile applies once it closes
        };
        _gs.PropertyChanged += OnSetting;
        _w.SetTucked(_gs.ThinLine); // before the first frame, so the pill never shows at full height first
    }

    /// <summary>Snapshot and smoke runs: never checks, so the window that happens to be in front never changes the images.</summary>
    internal bool Frozen { get; set; }

    /// <summary>Starts with the window in front. Call once, after the pill is placed.</summary>
    public void Start()
    {
        if (Frozen) return;
        _started = true;
        _game = _shell.Mode == ShellMode.GameBar;
        OnForeground(Native.GetForegroundWindow());
    }

    static bool Ours(nint hwnd)
    {
        Native.GetWindowThreadProcessId(hwnd, out var pid);
        return pid == (uint)Environment.ProcessId;
    }

    /// <summary>The settings ask for making room: the thin line is never in the way, so it does not.</summary>
    bool Wanted => _gs.MakeRoomForTabs && !_gs.ThinLine;
    bool Active => _started && Wanted && !_game;

    void OnSetting(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(GeneralSettings.MakeRoomForTabs) or nameof(GeneralSettings.ThinLine))) return;
        if (!Wanted) { _watch.Stop(); Clear(); return; }
        _w.SetTucked(false); // the thin line went off: back to the pill now, and the check tucks it again if it has no room
        Follow(_front);
    }

    void OnForeground(nint hwnd)
    {
        // QNotch's own windows (the panel taking the keyboard, Settings) leave the pill as it is. The last other window is kept, so turning
        // the setting on from Settings watches the app behind it.
        if (hwnd == 0 || Ours(hwnd)) return;
        _front = hwnd;
        if (!_started || !Wanted) return;
        // A window coming to the front on another display leaves the watch on the window under the pill, where tabs still open and close.
        // It still checks: the window under the pill may have closed or hidden, and focus went elsewhere because of it.
        if (Elsewhere(hwnd)) { _retries = 0; _confirms = 0; Check(); _late.Stop(); _late.Start(); }
        else Follow(hwnd);
    }

    /// <summary>The window is on another display and does not reach onto the pill's.</summary>
    bool Elsewhere(nint hwnd)
    {
        if (_w.MonitorHandle == 0 || Native.MonitorFromWindow(hwnd, GameModeNative.MONITOR_DEFAULTTONEAREST) == _w.MonitorHandle) return false;
        if (RoomNative.DwmGetWindowAttribute(hwnd, RoomNative.DWMWA_EXTENDED_FRAME_BOUNDS, out RECT r, Marshal.SizeOf<RECT>()) != 0
            && !Native.GetWindowRect(hwnd, out r)) return false;
        var d = _w.MonitorBounds;
        return r.Right <= d.Left || r.Left >= d.Right || r.Bottom <= d.Top || r.Top >= d.Bottom;
    }

    /// <summary>Watches the window in front (where tabs open and close) when it is an app on the pill's display, and checks now.</summary>
    void Follow(nint hwnd)
    {
        if (hwnd != 0 && _nudge.AppOf(hwnd) is not null) _watch.Watch(hwnd);
        else _watch.Stop();
        _retries = 0;
        _confirms = 0;
        Check();
        _late.Stop();
        _late.Start(); // a window that just came up may still be laying out its title bar
    }

    /// <summary>Back to the own spot, untucked unless the pill is always the thin line, and any answer still on its way is dropped.</summary>
    void Clear()
    {
        _seq++;
        _settle.Stop();
        _late.Stop();
        _confirm.Stop();
        _confirms = 0;
        _last = null;
        _pending = null;
        _applied = new RoomChoice(false, _nudge.OwnSpot);
        _w.SetTucked(_gs.ThinLine);
        _nudge.MakeRoom(null);
        _placedOwn = _nudge.OwnSpot;
        Say(_gs.ThinLine ? "always a thin line" : "own spot");
    }

    /// <summary>Logs where the pill went, only when that changes: enough to see why it moved without a line per check.</summary>
    void Say(string what)
    {
        if (what == _said) return;
        _said = what;
        Log.Info($"Make room for tabs: {what}");
    }

    void Check()
    {
        _settle.Stop();
        if (!Active) { Clear(); return; }
        if (_nudge.Held) return; // the drop checks again
        if (_running) { _again = true; return; } // one check at a time: the newest request runs when this one is back
        var bounds = _w.MonitorBounds;
        var scale = _w.Scale;
        if (bounds.Width <= 0 || scale <= 0) return; // no display for a moment (sleep, remote desktop): the display change checks again
        _running = true;
        var step = StepDip * scale;
        var count = (int)(bounds.Width / step);
        var firstPx = bounds.Left + step / 2;
        var y = bounds.Top + (int)Math.Round(NotchWindow.PillH / 2 * scale);
        var first = (firstPx - _w.CenterPx) / scale;
        var seq = ++_seq;
        Task.Run(() => Sample(firstPx, step, count, y, bounds)).ContinueWith(t =>
        {
            var answer = t.IsCompletedSuccessfully ? t.Result : new Answer(null, "");
            _w.Dispatcher.BeginInvoke(() =>
            {
                _running = false;
                if (_again) { _again = false; Check(); return; } // asked again meanwhile: that answer is the one to use
                if (seq != _seq) return; // cleared meanwhile
                if (answer.Empty is null)
                {
                    _pending = null; // a confirmation needs two answers in a row
                    // Leave the pill as it is, and ask again up to twice, 750 ms apart: a browser busy opening tabs often misses one answer.
                    // With Each app has its own, the app switch left its glide to this check: the pill still goes to the new app's spot.
                    if (_placedOwn != _nudge.OwnSpot && _shell.Mode == ShellMode.Collapsed) { _nudge.MakeRoom(null); _placedOwn = _nudge.OwnSpot; _applied = new RoomChoice(_applied?.Tuck == true, _placedOwn.Value); }
                    Say($"no answer from {(answer.Busy.Length > 0 ? answer.Busy : "a window")}");
                    if (_retries++ < 2) { _late.Stop(); _late.Start(); }
                    return;
                }
                _retries = 0;
                var samples = new Samples(answer.Empty, first, bounds);
                // A new place needs two answers in a row that agree (NotchPlacement.Confirm). An app that keeps answering differently gets
                // MaxConfirms extra checks per change, then leaves the pill as it is.
                var now = Environment.TickCount64;
                var choice = Choose(samples);
                switch (choice is { } c ? NotchPlacement.Confirm(c, _applied, _pending, _pendingAt, now) : RoomStep.Apply)
                {
                    case RoomStep.Ask:
                        _pending = choice;
                        _pendingAt = now;
                        _confirm.Stop();
                        if (_confirms++ < NotchPlacement.MaxConfirms) _confirm.Start();
                        return;
                    case RoomStep.Wait:
                        if (!_confirm.IsEnabled) _confirm.Start();
                        return;
                }
                _pending = null;
                _confirms = 0;
                _confirm.Stop();
                _last = samples;
                Decide();
            });
        }, TaskScheduler.Default);
    }

    void Decide()
    {
        // Only the collapsed pill moves: an open panel stays under the pointer, and the check on closing catches up.
        if (_last is not { } l || !Active || _shell.Mode != ShellMode.Collapsed) return;
        if (!l.Bounds.Equals(_w.MonitorBounds)) { Check(); return; }
        var own = _nudge.OwnSpot;
        var choice = NotchPlacement.Room(l.Empty, l.First, StepDip, own, _w.PillWidth, _w.MaxNotchX);
        _applied = choice;
        _w.SetTucked(choice.Tuck);
        _placedOwn = own;
        _nudge.MakeRoom(choice.Tuck || choice.X == own ? null : choice.X);
        Say(choice.Tuck ? "tucked" : choice.X == own ? "own spot" : "moved aside");
    }

    /// <summary>Where <paramref name="l"/> would place the collapsed pill now, or null when nothing would be placed.</summary>
    RoomChoice? Choose(Samples l) =>
        !Active || _shell.Mode != ShellMode.Collapsed || !l.Bounds.Equals(_w.MonitorBounds) ? null
        : NotchPlacement.Room(l.Empty, l.First, StepDip, _nudge.OwnSpot, _w.PillWidth, _w.MaxNotchX);

    /// <summary>Which points along the line are empty: each point asks the window on top there. Runs on the thread pool.</summary>
    static Answer Sample(double firstPx, double step, int count, int y, RECT display)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var layers = Layers(y, display);
        var empty = new bool[count];
        for (var i = 0; i < count; i++)
        {
            var x = (int)Math.Round(firstPx + i * step);
            Layer? top = null;
            foreach (var l in layers) if (x >= l.Rect.Left && x < l.Rect.Right) { top = l; break; }
            if (top is not { Counts: true } layer) { empty[i] = true; continue; } // nothing there, or the desktop, taskbar, Start or search
            // An app that is not DPI aware expects its own scaled coordinates; for an aware one this changes nothing.
            var pt = new POINT { X = x, Y = y };
            RoomNative.PhysicalToLogicalPointForPerMonitorDPI(layer.Hwnd, ref pt);
            var lParam = (nint)(((pt.Y & 0xFFFF) << 16) | (pt.X & 0xFFFF));
            if (RoomNative.SendMessageTimeout(layer.Hwnd, RoomNative.WM_NCHITTEST, 0, lParam, RoomNative.SMTO_ABORTIFHUNG, 100, out var hit) == 0)
            {
                // A window of a process running as administrator may not be asked (UIPI): it counts as empty, as before this feature.
                if (Marshal.GetLastPInvokeError() == ERROR_ACCESS_DENIED) { empty[i] = true; continue; }
                return new Answer(null, NotchNudge.NameOf(layer.Hwnd) ?? "");
            }
            empty[i] = NotchPlacement.IsEmpty((long)hit);
            if (clock.ElapsedMilliseconds > DeadlineMs) return new Answer(null, NotchNudge.NameOf(layer.Hwnd) ?? ""); // slow answers: leave the pill as it is
        }
        return new Answer(empty, "");
    }

    /// <summary>The shown windows that cross the line on this display, top to bottom, down to the first one that spans the whole line.
    /// Skipped: QNotch's own windows, click-through windows and floating tool windows that never take focus (overlays like QNotch's
    /// pill), minimized and cloaked ones (other virtual desktops, suspended apps). The desktop, taskbar, Start and search do not count:
    /// the line over them is empty.</summary>
    static List<Layer> Layers(int y, RECT display)
    {
        var layers = new List<Layer>();
        var self = (uint)Environment.ProcessId;
        var h = RoomNative.GetTopWindow(0);
        for (var n = 0; h != 0 && n < 4000; n++, h = RoomNative.GetWindow(h, RoomNative.GW_HWNDNEXT))
        {
            if (!Native.IsWindowVisible(h) || GameModeNative.IsIconic(h)) continue;
            Native.GetWindowThreadProcessId(h, out var pid);
            if (pid == self) continue;
            var ex = (long)Native.GetWindowLongPtr(h, RoomNative.GWL_EXSTYLE);
            if ((ex & Native.WS_EX_TRANSPARENT) != 0) continue;
            if ((ex & Native.WS_EX_TOOLWINDOW) != 0 && (ex & Native.WS_EX_NOACTIVATE) != 0) continue;
            if (RoomNative.DwmGetWindowAttribute(h, RoomNative.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) continue;
            if (RoomNative.DwmGetWindowAttribute(h, RoomNative.DWMWA_EXTENDED_FRAME_BOUNDS, out RECT r, Marshal.SizeOf<RECT>()) != 0
                && !Native.GetWindowRect(h, out r)) continue;
            if (y < r.Top || y >= r.Bottom || r.Right <= display.Left || r.Left >= display.Right) continue;
            layers.Add(new Layer(h, r, NotchNudge.NameOf(h) is not null));
            if (r.Left <= display.Left && r.Right >= display.Right) break; // nothing below shows on the line
        }
        return layers;
    }

    public void Dispose() => _watch.Dispose();
}

/// <summary>
/// The window in front moved, changed size or changed its title. The title comes from the shell hook (<see cref="ShellHookWatcher"/>), which
/// costs nothing while the app is busy. Moves need EVENT_OBJECT_LOCATIONCHANGE scoped to the window's process: Windows cannot scope it to
/// one window, and moving the mouse over the app raises over a hundred cursor events a second. So any event that is not about the window
/// itself (a caret, the cursor, another of its windows) pauses the hook for 200 ms on a plain thread timer, and the window's rectangle
/// tells afterwards whether it moved.
/// </summary>
internal sealed unsafe class TitleBarWatcher : IDisposable
{
    const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
    internal const int PauseMs = 200;
    static TitleBarWatcher? _instance;
    readonly ShellHookWatcher _shellHook;
    nint _hook, _hwnd, _timer;
    uint _pid;
    RECT _rect;
    int _title;

    public event Action? Changed;

    public TitleBarWatcher(ShellHookWatcher shellHook)
    {
        _shellHook = shellHook;
        shellHook.Redrawn += hwnd =>
        {
            if (hwnd == 0 || hwnd != _hwnd) return;
            var title = TitleHash(hwnd);
            if (title != _title) Report();
        };
    }

    public void Watch(nint hwnd)
    {
        if (hwnd == _hwnd && (_hook != 0 || _timer != 0)) return;
        Stop();
        if (hwnd == 0) return;
        Native.GetWindowThreadProcessId(hwnd, out _pid);
        if (_pid == 0) return;
        _shellHook.Start();
        _instance = this;
        _hwnd = hwnd;
        Remember();
        Hook();
    }

    public void Stop()
    {
        Unhook();
        if (_timer != 0) GameModeNative.KillTimer(0, _timer);
        _timer = 0; _hwnd = 0;
    }

    void Hook() => _hook = Native.SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE, 0, &Callback, _pid, 0, Native.WINEVENT_OUTOFCONTEXT);

    void Unhook()
    {
        if (_hook != 0) Native.UnhookWinEvent(_hook);
        _hook = 0;
    }

    void Remember()
    {
        Native.GetWindowRect(_hwnd, out _rect);
        _title = TitleHash(_hwnd);
    }

    void Report()
    {
        Remember();
        Changed?.Invoke();
    }

    /// <summary>The window's title as a hash, read without sending the window a message.</summary>
    static int TitleHash(nint hwnd)
    {
        Span<char> buffer = stackalloc char[512];
        fixed (char* p = buffer)
        {
            var n = RoomNative.InternalGetWindowText(hwnd, p, buffer.Length);
            return string.GetHashCode(buffer[..Math.Max(0, n)]);
        }
    }

    [UnmanagedCallersOnly]
    static void Callback(nint hook, uint evt, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        try
        {
            if (_instance is not { } s || s._hook == 0) return;
            // idObject 0 is OBJID_WINDOW.
            if (idObject == 0 && idChild == 0 && hwnd == s._hwnd) { s.Report(); return; }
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
            if (Native.GetWindowRect(s._hwnd, out var r) && !r.Equals(s._rect)) s.Report();
        }
        catch { /* never throw into native code */ }
    }

    public void Dispose() => Stop();
}

internal static unsafe partial class RoomNative
{
    public const uint WM_NCHITTEST = 0x84, SMTO_ABORTIFHUNG = 0x2, GW_HWNDNEXT = 2;
    public const int GWL_EXSTYLE = -20, DWMWA_EXTENDED_FRAME_BOUNDS = 9, DWMWA_CLOAKED = 14;

    [LibraryImport("user32.dll")] public static partial nint GetTopWindow(nint hwnd);
    [LibraryImport("user32.dll")] public static partial nint GetWindow(nint hwnd, uint cmd);
    [LibraryImport("dwmapi.dll")] public static partial int DwmGetWindowAttribute(nint hwnd, int attr, out int value, int size);
    [LibraryImport("dwmapi.dll")] public static partial int DwmGetWindowAttribute(nint hwnd, int attr, out RECT value, int size);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true)]
    public static partial nint SendMessageTimeout(nint hwnd, uint msg, nint wParam, nint lParam, uint flags, uint timeout, out nint result);

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool PhysicalToLogicalPointForPerMonitorDPI(nint hwnd, ref POINT point);

    [LibraryImport("user32.dll")]
    public static partial int InternalGetWindowText(nint hwnd, char* text, int max);
}
