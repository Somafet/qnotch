using System.Windows.Media;
using System.Windows.Threading;
using QNotch.Core;
using QNotch.Interop;
using QNotch.Modules;
using QNotch.Theme;

namespace QNotch.Shell;

/// <summary>
/// The pill on every display (spec/all-displays.md): a <see cref="Satellite"/> per display, and the notch window moving to the display in use.
/// Does nothing while the setting is off or one display is connected. Display events drive it; nothing runs while idle.
/// </summary>
internal sealed class AllDisplays
{
    /// <summary>A display missing for this long is disconnected: waking can list no displays, or only some, for a moment.</summary>
    const int MissingMs = 2000;

    readonly NotchWindow _w;
    readonly ShellController _shell;
    readonly GeneralSettings _gs;
    readonly Registry<SegmentDescriptor> _segments;
    readonly Dictionary<string, Satellite> _satellites = [];
    /// <summary>Displays that are not listed right now, and since when.</summary>
    readonly Dictionary<string, long> _missing = [];
    DispatcherTimer? _expiry;
    string? _active, _game;

    public AllDisplays(NotchWindow window, ShellController shell, GeneralSettings settings, Registry<SegmentDescriptor> segments)
    {
        _w = window; _shell = shell; _gs = settings; _segments = segments;
    }

    public bool On => _satellites.Count > 0;
    /// <summary>The notch window is between two displays.</summary>
    public bool Moving => _to is not null;
    /// <summary>The satellites that show, by their place among the displays.</summary>
    public IEnumerable<Satellite> Shown => _satellites.Values.Where(s => !s.Parked && s.IsVisible).OrderBy(s => s.Number);
    /// <summary><see cref="On"/> changed.</summary>
    public event Action? Changed;

    public void Start()
    {
        _w.ActiveDisplay = () => On ? Monitors.Find(_active!) ?? _satellites[_active!].Display : null;
        _w.DisplaysChanged += Sync;
        _shell.ModeChanged += m =>
        {
            foreach (var s in _satellites.Values)
                if (m == ShellMode.GameBar) s.Hide(); else s.Show();
        };
        Sync();
    }

    /// <summary>The setting or the connected displays changed.</summary>
    public void Sync()
    {
        var was = On;
        var all = Monitors.List();
        if (!_gs.AllDisplays) Stop();
        else if (On || all.Count > 1)
        {
            Arrive();
            foreach (var m in all) _missing.Remove(m.Device);
            foreach (var d in _satellites.Keys.Where(d => all.All(m => m.Device != d))) _missing.TryAdd(d, Environment.TickCount64);
            if (_active is null || !_satellites.ContainsKey(_active) && all.All(m => m.Device != _active)) _active = Monitors.Get(_gs.MonitorIndex).Device;
            for (var i = 0; i < all.Count; i++)
            {
                var m = all[i];
                if (!_satellites.TryGetValue(m.Device, out var s)) _satellites[m.Device] = s = New(m);
                s.Number = i + 1;
                s.Place(m);
            }
            Expire();
        }
        else if (all.Count == 1) _active ??= all[0].Device;
        if (was || On) Update();
        if (was != On) Changed?.Invoke();
    }

    /// <summary>Drops the displays that stayed away, and goes back to a single pill with one display left.</summary>
    void Expire()
    {
        _expiry?.Stop();
        var connected = _satellites.Values.Where(s => !_missing.ContainsKey(s.Display.Device)).OrderBy(s => s.Number).ToList();
        if (connected.Count == 0) return; // nothing to move to: the next display event decides
        foreach (var d in _missing.Where(m => Environment.TickCount64 - m.Value >= MissingMs).Select(m => m.Key).ToList())
        {
            if (d == _active)
            {
                _shell.ClosePanel();
                _active = connected[0].Display.Device; // the main display is first
                _shell.Nudge.MoveTo(connected[0].X, connected[0].App);
            }
            Remove(d);
        }
        if (connected.Count == 1 && _missing.Count == 0) Remove(connected[0].Display.Device);
        if (_missing.Count == 0) return;
        if (_expiry is null)
        {
            _expiry = new DispatcherTimer(DispatcherPriority.Normal, _w.Dispatcher);
            _expiry.Tick += (_, _) => Sync();
        }
        _expiry.Interval = TimeSpan.FromMilliseconds(Math.Max(50, MissingMs - (Environment.TickCount64 - _missing.Values.Min())));
        _expiry.Start();
    }

    void Remove(string device)
    {
        _missing.Remove(device);
        if (_game == device) _game = null;
        if (_satellites.Remove(device, out var s)) s.Close();
    }

    void Stop()
    {
        _expiry?.Stop();
        Arrive();
        foreach (var d in _satellites.Keys.ToList()) Remove(d);
        _active = null;
    }

    /// <summary>Shows what should show, and places the notch window.</summary>
    void Update()
    {
        foreach (var s in _satellites.Values)
        {
            s.Park(Hidden(s));
            if (_shell.Mode != ShellMode.GameBar && !s.IsVisible) s.Show();
        }
        if (_w.IsCloaked != ActiveMissing) _w.Cloak(ActiveMissing); // an open panel stays open, unseen
        if (_shell.Mode == ShellMode.Collapsed) _w.MoveCollapsed(_w.PillWidth, keepPanel: false);
        else _w.Reposition();
    }

    /// <summary>Every pill shows what the notch window's does.</summary>
    internal void ApplyStyle(PillPlan plan) { foreach (var s in _satellites.Values) s.ApplyStyle(plan, _shell.States); }
    internal void SyncLevel() { foreach (var s in _satellites.Values) s.GlassSheen.Level = _w.GlassSheen.Level; }

    bool ActiveMissing => On && _missing.ContainsKey(_active!);
    /// <summary>The satellite under the notch window, on a display that is gone, or under a game.</summary>
    bool Hidden(Satellite s) => s.Display.Device is var d && (d == _active && _to != s || d == _game || _missing.ContainsKey(d));

    Satellite New(MonitorInfo m)
    {
        var s = new Satellite(_w, m, _segments, _shell.Presentation, _shell.Parts) { X = Spot };
        s.ApplyStyle(ThemeManager.Style?.Pictures?.Pill ?? PillPlan.Usual, _shell.States);
        s.SetTucked(_gs.ThinLine);
        s.Hovered += _shell.SatelliteHover;
        s.Clicked += _shell.SatelliteClick;
        s.Pressed += _shell.SatellitePressed;
        s.Held += _shell.SuppressHover;
        s.Dropped += (s, x) => _shell.Nudge.DropElsewhere(s, x);
        s.Surface.DragLeave += (_, _) => _shell.SatelliteDragLeft();
        _w.HookDrags(s.Surface, (enter, files) => _shell.SatelliteDrag(s, enter, files));
        return s;
    }

    /// <summary>The display with the pointer, or null where there is nothing to choose.</summary>
    public string? UnderPointer => On && Native.GetCursorPos(out var p)
        ? Monitors.List().Find(m => p.X >= m.Bounds.Left && p.X < m.Bounds.Right && p.Y >= m.Bounds.Top && p.Y < m.Bounds.Bottom)?.Device : null;

    /// <summary>The display of a monitor handle, while there are satellites.</summary>
    public string? DeviceOf(nint monitor) => On ? Monitors.List().Find(m => m.Handle == monitor)?.Device : null;

    // ---------- moving the notch window ----------

    Satellite? _to;
    Action? _arrived;
    int _frames;
    TimeSpan _lastFrame;

    /// <summary>Moves the notch window to another display. The satellite there stays in front until the window drew the same pill under it, then
    /// they trade places; the satellite on the old display takes over at once.</summary>
    public void MoveTo(string? display)
    {
        if (display is null || display == _active || display == _game || _missing.ContainsKey(display) || _shell.Nudge.Held || _satellites.Values.Any(s => s.IsHeld)
            || !_satellites.TryGetValue(display, out var to)) return;
        Arrive();
        var from = _satellites[_active!];
        (from.X, from.App) = (_shell.Nudge.OwnSpot, _shell.Nudge.App); // never where making room put it: that display's pill does not make room
        (_active, _to) = (display, to);
        from.Park(Hidden(from)); // it shows under the notch window until the next line
        _w.Cloak(true);
        _w.MoveCollapsed(to.PillWidth, keepPanel: _shell.Mode == ShellMode.Expanded);
        _shell.Nudge.MoveTo(to.X, to.App);
        _frames = 0;
        CompositionTarget.Rendering += OnFrame;
    }

    /// <summary>Runs when the window has arrived: now, unless it is between two displays. A keyboard action never waits: it opens at once, unseen.</summary>
    public void WhenArrived(Action action)
    {
        if (!Moving || Motion.Instant) action();
        else _arrived = action;
    }

    void OnFrame(object? sender, EventArgs e)
    {
        var time = ((RenderingEventArgs)e).RenderingTime;
        if (time == _lastFrame) return;
        _lastFrame = time;
        // The first frame draws the pill at its new place; the third starts only after it was presented.
        if (++_frames == 3) Arrive();
    }

    void Arrive()
    {
        if (_to is not { } to) return;
        CompositionTarget.Rendering -= OnFrame;
        _to = null;
        _w.Cloak(ActiveMissing);
        to.Park(true);
        var action = _arrived;
        _arrived = null;
        action?.Invoke();
        _shell.Arrived();
    }

    // ---------- games (spec/all-displays.md, Delivery: no game bar per display yet) ----------

    /// <summary>A detected game covers this display, or none. Its display shows nothing; a panel there closes and another display takes over.</summary>
    public void SetGame(string? display)
    {
        if (display == _game || !On) return;
        _game = display;
        if (_game is not null && _game == _active)
        {
            _shell.ClosePanel();
            var free = _satellites.Values.Where(s => s.Display.Device != _game && !_missing.ContainsKey(s.Display.Device)).OrderBy(s => s.Number).ToList();
            MoveTo((free.Find(s => s.Display.Device == UnderPointer) ?? free.FirstOrDefault())?.Display.Device);
        }
        foreach (var s in _satellites.Values) s.Park(Hidden(s));
    }

    // ---------- following the notch window ----------

    double Spot => _gs.NotchPosition == NotchPositionMode.PerApp ? 0 : _gs.NotchX;

    /// <summary>The pill was dropped somewhere else, or centered: with one spot for every app, every display follows.</summary>
    public void SpotChanged()
    {
        if (_gs.NotchPosition == NotchPositionMode.PerApp) return;
        foreach (var s in _satellites.Values) s.Glide(_gs.NotchX);
    }

    /// <summary>An app came to the front on a satellite's display: with a spot per app, the pill there moves to that app's spot.</summary>
    public void AppInFront(nint monitor, string app, double spot)
    {
        if (DeviceOf(monitor) is not { } device || !_satellites.TryGetValue(device, out var s) || s.App == app) return;
        s.App = app;
        if (_gs.NotchPosition == NotchPositionMode.PerApp) s.Glide(spot);
    }

    public void ShowPeek(PeekContent? content) { foreach (var s in _satellites.Values) s.ShowPeek(content); }

    public void SyncThinLine() { foreach (var s in _satellites.Values) s.SetTucked(_gs.ThinLine); }

    public void SyncSegments() { foreach (var s in _satellites.Values) s.Sync(); }

    public void ReassertTopmost() { foreach (var s in _satellites.Values) s.Place(); }
}
