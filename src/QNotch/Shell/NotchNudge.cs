using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using QNotch.Core;
using QNotch.Interop;
using QNotch.Shell.GameMode;
using QNotch.Theme;

namespace QNotch.Shell;

/// <summary>
/// Moving the notch sideways, out of the way of tab strips. Grab the pill (or the empty part of the open panel's header) and
/// fling it: it keeps its momentum, springs into place and snaps to the center or a screen edge when it lands near one.
/// Carry it onto another display and it moves there (<see cref="GeneralSettings.MonitorIndex"/>).
/// Settings, General, Notch position decides where it stays (spec/notch-position.md): one spot whatever app is in front
/// (<see cref="GeneralSettings.NotchX"/>), or a spot per app (<see cref="GeneralSettings.NotchSpots"/>) restored when that app comes to the
/// front, with a one-time peek the first time it moves by itself.
/// Nothing runs while idle: the spring hooks Rendering only while the notch moves, the app lookup runs on foreground change.
/// </summary>
internal sealed class NotchNudge
{
    internal const double Slop = 5;
    const double Magnet = 56, Throw = 0.16, HeaderH = 58, Edge = 10000;
    // Parts of the Windows shell, not apps: switching to them must not move the notch.
    static readonly HashSet<string> ShellProcesses = new(StringComparer.OrdinalIgnoreCase)
        { "StartMenuExperienceHost.exe", "SearchHost.exe", "ShellExperienceHost.exe", "LockApp.exe" };

    readonly NotchWindow _w;
    readonly ShellController _shell;
    readonly GeneralSettings _gs;
    readonly SettingsStore _store;
    string _app = "";
    bool _armed, _dragging, _reopen;
    double _grabPx, _grabX, _x, _v, _target, _stiffness, _damping;
    readonly Fling _fling = new();
    bool _animating;
    long _last;

    public NotchNudge(NotchWindow w, ShellController shell, GeneralSettings gs, SettingsStore store, ForegroundWatcher foreground)
    {
        _w = w; _shell = shell; _gs = gs; _store = store;
        _w.Surface.MouseLeftButtonDown += OnDown;
        _w.Surface.MouseMove += OnMove;
        _w.Surface.MouseLeftButtonUp += OnUp;
        _w.Surface.LostMouseCapture += (_, _) =>
        {
            var dropped = _dragging;
            if (_dragging) Drop();
            else if (_armed) _shell.SuppressHover(false); // a press that ended without a drag (released, or capture taken away)
            _armed = false;
            if (dropped) SpotChanged?.Invoke(); // only now: making room waits while the pill is held
        };
        foreground.Changed += OnForeground;
        _shell.ModeChanged += m => { if (m == ShellMode.GameBar) { StopSpring(); _reopen = false; Jump(_target = Spot(_app)); Settled(); } };
    }

    /// <summary>Places the notch for the app in front, without motion. Call once at startup.</summary>
    public void Start()
    {
        _app = AppOf(Native.GetForegroundWindow()) ?? "";
        Jump(_target = Spot(_app));
    }

    /// <summary>The pill is pressed or being dragged.</summary>
    internal bool Held => _armed;
    /// <summary>Where the pill is or is going, in DIPs from its display's center.</summary>
    internal double Target => _target;

    /// <summary>The app whose spot the pill keeps with a spot per app.</summary>
    internal string App => _app;

    /// <summary>The pill's own spot for the app in front (DIPs from the display's center, ±10000 for an edge).</summary>
    internal double OwnSpot => Spot(_app);

    /// <summary>A saved spot changed (a drop, Reset, Notch position): making room checks again from it.</summary>
    internal event Action? SpotChanged;

    double? _room;

    /// <summary>Making room for tabs is on: it checks the new app's windows and places the pill itself, so an app switch does not glide first.</summary>
    internal Func<bool>? RoomFollows { get; set; }

    /// <summary>Making room for tabs (spec/notch-position.md): sit at <paramref name="x"/> instead of the own spot, or at the own spot (null).
    /// Never saved. A pressed or dragged pill stays under the pointer.</summary>
    internal void MakeRoom(double? x)
    {
        _room = x;
        if (_armed || _shell.Mode == ShellMode.GameBar) return;
        var to = x ?? Spot(_app);
        if (Math.Abs(to - _target) < 0.5) return;
        Glide(to, fling: false);
    }

    /// <summary>The window moved to another display: the pill sits at that display's spot, without motion.</summary>
    internal void MoveTo(double x, string app)
    {
        _app = app;
        StopSpring();
        Jump(_target = x);
        _shell.SuppressHover(false);
    }

    /// <summary>Settings, General, Reset: centers the pill, and with a spot per app forgets every app's spot.</summary>
    public void ResetAll()
    {
        _gs.NotchX = 0;
        if (Mode == NotchPositionMode.PerApp) _gs.NotchSpots.Clear();
        _store.Save("general", _gs);
        _shell.Displays.SpotChanged();
        Glide(0, fling: false);
        SpotChanged?.Invoke();
    }

    /// <summary>Settings, General, Notch position changed. One spot keeps the pill where it is now; per app moves it to the front app's
    /// spot. Either way the user has seen the choice, so the per-app hint never peeks.</summary>
    public void SetMode(NotchPositionMode mode)
    {
        // Where the pill stays: its target while it slides there or once it has settled (keeps "flush with the edge"), else where a click
        // stopped its slide.
        // A pill that made room for tabs is away from its spot: the spot it would go back to is the one to keep.
        if (mode == NotchPositionMode.Everywhere && _room is not null) _gs.NotchX = Spot(_app);
        else if (mode == NotchPositionMode.Everywhere)
            _gs.NotchX = _animating || Math.Abs(_x - Math.Clamp(_target, -_w.MaxNotchX, _w.MaxNotchX)) < 0.5 ? _target : _x;
        _gs.NotchSpotHintShown = true;
        _gs.NotchPosition = mode;
        _store.Save("general", _gs);
        if (mode == NotchPositionMode.PerApp) Glide(Spot(_app), fling: false);
        SpotChanged?.Invoke();
    }

    NotchPositionMode Mode => _gs.NotchPosition ?? NotchPositionMode.Everywhere;

    // ---------- pointer ----------

    void OnDown(object s, MouseButtonEventArgs e)
    {
        if (e.Handled || _shell.Mode == ShellMode.GameBar) return;
        // Open panel: only the header strip is a handle (cards and tabs have their own drags and clicks).
        if (_shell.Mode == ShellMode.Expanded && (_w.PanelLayer.Visibility != Visibility.Visible || e.GetPosition(_w.PanelLayer).Y > HeaderH)) return;
        e.Handled = true;
        if (e.ClickCount == 2) { Remember(0); Glide(0, fling: true); SpotChanged?.Invoke(); return; }
        _shell.SuppressHover(true); // no dwell opening under a pressed button
        _armed = true;
        _grabPx = CursorPx();
        _grabX = _x = Math.Clamp(_x, -_w.MaxNotchX, _w.MaxNotchX);
        StopSpring();
        _w.Surface.CaptureMouse();
    }

    void OnMove(object s, MouseEventArgs e)
    {
        if (!_armed) return;
        if (!Native.GetCursorPos(out var p)) return;
        if (_dragging && !_shell.Displays.On && Native.MonitorFromPoint(p, GameModeNative.MONITOR_DEFAULTTONEAREST) is var mon && mon != _w.MonitorHandle) Hop(mon, p.X);
        var dx = (p.X - _grabPx) / _w.Scale;
        if (!_dragging)
        {
            if (Math.Abs(dx) < Slop) return;
            _dragging = true;
            _fling.Clear();
            _reopen = _shell.Mode == ShellMode.Expanded && _gs.Pinned;
            _shell.ClosePanel(); // the panel folds back into the pill you are carrying
        }
        var max = _w.MaxNotchX;
        _x = Math.Clamp(_grabX + dx, -max, max);
        _v = _fling.Add(_x);
        _w.SetNotchX(_x, Squash(_v));
    }

    void OnUp(object s, MouseButtonEventArgs e)
    {
        if (!_armed) return;
        e.Handled = true;
        var dragged = _dragging;
        _w.Surface.ReleaseMouseCapture(); // Drop runs from LostMouseCapture
        if (dragged) return;
        _shell.SuppressHover(false);
        if (_shell.Mode == ShellMode.Collapsed) _shell.OpenFromClick(); // a plain click opens, no dwell needed
    }

    /// <summary>The pointer crossed onto another display: the notch moves there and stays where the pointer holds it.</summary>
    void Hop(nint mon, double cursorPx)
    {
        var index = Monitors.List().FindIndex(m => m.Handle == mon);
        if (index < 0) return;
        var held = (cursorPx - _w.CenterPx) / _w.Scale - _x;
        _gs.MonitorIndex = index; // the shell saves it and re-anchors the window
        _grabPx = cursorPx;
        _grabX = _x = (cursorPx - _w.CenterPx) / _w.Scale - held;
        _fling.Clear();
    }

    void Drop()
    {
        _dragging = false;
        _room = null;
        var land = Land(_x, _v, _w.MaxNotchX);
        Remember(land);
        Glide(land, fling: true);
    }

    /// <summary>Where a pill let go at <paramref name="x"/> stays: project the momentum, then let the magnets pull (center, or flush with an edge).</summary>
    internal static double Land(double x, double velocity, double max)
    {
        var land = Math.Clamp(x + velocity * Throw, -max, max);
        if (Math.Abs(land) < Magnet) return 0;
        return max - Math.Abs(land) < Magnet ? Math.Sign(land) * Edge : land;
    }

    double CursorPx() => Native.GetCursorPos(out var p) ? p.X : _grabPx;
    static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
    static double Squash(double v) => 1 + Math.Min(Math.Abs(v) / 4000, 0.14);

    // ---------- per-app spots ----------

    void OnForeground(nint hwnd)
    {
        if (_dragging) return;
        if (_shell.Displays.On && hwnd != 0 && Native.MonitorFromWindow(hwnd, GameModeNative.MONITOR_DEFAULTTONEAREST) is var mon && mon != _w.MonitorHandle)
        {
            if (NameOf(hwnd) is { } other) _shell.Displays.AppInFront(mon, other, Spot(other));
            return;
        }
        if (AppOf(hwnd) is not { } app || app == _app) return;
        var from = Spot(_app); // the own spot, not where making room put the pill
        _app = app;
        if (Mode != NotchPositionMode.PerApp) return; // one spot: switching apps never moves it
        var to = Spot(app);
        if (NotchPlacement.ShouldHint(Mode, _gs.NotchSpotHintShown, from, to, _shell.Mode == ShellMode.Collapsed, _shell.Mode == ShellMode.GameBar)
            && _shell.Peek(Glyphs.Settings, NotchPlacement.HintText, "AccentBrush", NotchPlacement.HintMs) is not null)
        {
            _gs.NotchSpotHintShown = true;
            _store.Save("general", _gs);
        }
        if (RoomFollows?.Invoke() == true) return; // the room check that follows places it, at its spot or aside
        Glide(to, fling: false);
    }

    /// <summary>The app a foreground window belongs to ("chrome.exe"), or null for windows that must not move the notch:
    /// QNotch itself, the taskbar, desktop, Start and search, windows on another monitor, and processes we cannot read.</summary>
    internal string? AppOf(nint hwnd)
    {
        if (hwnd == 0 || hwnd == _w.Hwnd) return null;
        if (_w.MonitorHandle != 0 && Native.MonitorFromWindow(hwnd, GameModeNative.MONITOR_DEFAULTTONEAREST) != _w.MonitorHandle) return null;
        return NameOf(hwnd);
    }

    internal static string? NameOf(nint hwnd)
    {
        var app = GameModeNative.ProcessNameOf(hwnd, out var pid);
        if (app.Length == 0 || pid == (uint)Environment.ProcessId || ShellProcesses.Contains(app)) return null;
        // Explorer is both the shell and the file manager: only its folder windows count as an app.
        if (app.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) && Native.ClassNameOf(hwnd) != "CabinetWClass") return null;
        return app.ToLowerInvariant();
    }

    double Spot(string app) => NotchPlacement.Spot(Mode, _gs.NotchX, _gs.NotchSpots, app);

    /// <summary>A satellite was dropped at <paramref name="x"/>: with one spot for every app the notch window follows.</summary>
    internal void DropElsewhere(Satellite s, double x)
    {
        Remember(x, s.App);
        if (Mode == NotchPositionMode.Everywhere) Glide(x, fling: false);
        else s.Glide(x);
    }

    void Remember(double x) => Remember(x, _app);

    void Remember(double x, string app)
    { QNotch.Core.Analytics.Track("shell", "move_notch", "ui");
        if (Mode == NotchPositionMode.Everywhere) _gs.NotchX = x;
        else if (app.Length == 0) return;
        else if (x == 0) _gs.NotchSpots.Remove(app);
        else _gs.NotchSpots[app] = x;
        _store.Save("general", _gs);
        _shell.Displays.SpotChanged();
    }

    // ---------- spring ----------

    /// <summary>Springs to <paramref name="x"/> (beyond the max means flush with that edge). A fling bounces, an app switch glides.</summary>
    void Glide(double x, bool fling)
    {
        _target = x;
        if (!Motion.Enabled || _shell.Mode == ShellMode.GameBar) { Jump(x); Settled(); return; }
        _x = Math.Clamp(_x, -_w.MaxNotchX, _w.MaxNotchX);
        _stiffness = fling ? 260 : 170;
        _damping = 2 * Math.Sqrt(_stiffness) * (fling ? 0.55 : 0.9);
        _shell.SuppressHover(true); // the pill sliding under a resting pointer is not a hover
        if (_animating) return;
        _animating = true;
        _last = Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += OnFrame;
    }

    void OnFrame(object? s, EventArgs e)
    {
        var now = Stopwatch.GetTimestamp();
        var dt = Math.Min(Ms(now - _last) / 1000, 1 / 30.0);
        if (dt <= 0) return; // Rendering fires several times per frame for layered windows
        _last = now;
        var max = _w.MaxNotchX;
        var target = Math.Clamp(_target, -max, max);
        _v += (-_stiffness * (_x - target) - _damping * _v) * dt;
        _x += _v * dt;
        // An edge is a wall: the bounce happens against it, never past it.
        if (Math.Abs(_x) > max) { _x = Math.Sign(_x) * max; _v = -_v * 0.35; }
        if (Math.Abs(_x - target) < 0.3 && Math.Abs(_v) < 8) { StopSpring(); Jump(_target); Settled(); return; }
        _w.SetNotchX(_x, Squash(_v));
    }

    void StopSpring()
    {
        if (!_animating) return;
        _animating = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    void Jump(double x)
    {
        _v = 0;
        _x = Math.Clamp(x, -_w.MaxNotchX, _w.MaxNotchX);
        _w.SetNotchX(x);
    }

    void Settled()
    {
        _armed = false;
        _shell.SuppressHover(false);
        if (_reopen) { _reopen = false; _shell.OpenPanel(); }
    }
}

/// <summary>The momentum of a drag: where the pill was over the last 80 ms.</summary>
internal sealed class Fling
{
    readonly List<(long T, double X)> _samples = [];

    public void Clear() => _samples.Clear();

    /// <summary>The pill is at <paramref name="x"/> now; returns its speed in DIPs per second.</summary>
    public double Add(double x)
    {
        var now = Stopwatch.GetTimestamp();
        _samples.Add((now, x));
        _samples.RemoveAll(p => Stopwatch.GetElapsedTime(p.T, now).TotalMilliseconds > 80);
        return _samples.Count > 1 ? (x - _samples[0].X) / Math.Max(1, Stopwatch.GetElapsedTime(_samples[0].T, now).TotalMilliseconds) * 1000 : 0;
    }
}
