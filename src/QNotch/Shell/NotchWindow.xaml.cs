using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using QNotch.Core;
using QNotch.Interop;

namespace QNotch.Shell;

/// <summary>
/// The overlay window. Fixed size (max panel bounds), top-center of the chosen monitor; transparent pixels are hit-test transparent.
/// Per frame during open/close only the Surface size, corner radius and two opacities change; content is never re-measured.
/// Nothing runs while idle: the Rendering hook exists only during an animation.
/// </summary>
public partial class NotchWindow : Window
{
    public const double WinW = 760, WinH = 430, PanelW = 720, PanelH = 380, PillH = 38, PillR = 16, PanelR = Theme.PanelMetrics.Radius, TuckH = 5;
    internal const double TuckMs = 180;
    const double OpenMs = 240, CloseMs = 180;
    internal const double TabW = 40, TabGap = 2;

    nint _hwnd, _prevForeground;
    HwndSource _src = null!;
    bool _kb, _gameBar, _pillDirty, _pillExact;
    int _monitorIndex;
    double _offX, _offY, _gameH = 22, _gameOpacity = 0.7, _shift, _notchX;
    MonitorInfo _mon = new(0, default, true, 1);

    // Animation state. Frames come from CompositionTarget.Rendering (vsync paced), de-duplicated by RenderingTime because the
    // event fires several times per frame for layered windows. The hook exists only while an animation runs. The pacing is in NotchWindow.Motion.cs.
    bool _animating;
    double _open, _from, _to, _durMs, _pillW = 420;
    TimeSpan _lastFrame;

    public NotchWindow()
    {
        InitializeComponent();
        Theme.ThemeManager.Cover(this);
        Surface.MouseEnter += (_, _) => HoverEntered?.Invoke();
        Surface.MouseLeave += (_, _) => { Light.Point(null); HoverLeft?.Invoke(); };
        // A glass panel's rim lights up near the pointer (GlassLight: nothing without glass, with reduced motion or while collapsed).
        Surface.MouseMove += (_, e) => { if (_open > 0 && !_gameBar) Light.Point(e.GetPosition(Light)); };
        Glance.MouseEnter += (_, _) => HoverEntered?.Invoke();
        Glance.MouseLeave += (_, _) => HoverLeft?.Invoke();
        // Bubbling KeyDown: an open ComboBox or menu gets Esc first.
        KeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled) { EscPressed?.Invoke(); e.Handled = true; } };
        Deactivated += (_, _) => { if (_kb) { DisableKeyboard(); KeyboardFocusLost?.Invoke(); } };
        Glance.IsVisibleChanged += (_, e) =>
        {
            if (!(bool)e.NewValue || _tuck > 0) return; // a tucked pill keeps its glance strip hidden
            if (Motion.Instant) Glance.BeginAnimation(OpacityProperty, null); // a keyboard close shows it at once
            else FadeIn(Glance, 160);
        };
        Surface.SizeChanged += (_, _) => ClampShift();
        Glance.SizeChanged += (_, _) => ClampShift();
        HookDrags(Surface, (enter, files) => FileDragOver?.Invoke(enter, files) == true);
    }

    /// <summary>OLE drag: mouse events are suspended during a drag, so the drag events stand in for hover. The preview (tunneling) events
    /// reach the surface even when a child (a drop screen tile) handles the drag, so hover keeping never depends on who takes it.
    /// A satellite's surface is hooked too: one drag crosses from window to window.</summary>
    internal void HookDrags(UIElement surface, Func<bool, string[], bool> over)
    {
        surface.PreviewDragEnter += (_, e) => OnDragAlive(e, enter: true, over);
        surface.PreviewDragOver += (_, e) => OnDragAlive(e, enter: false, over);
        surface.DragEnter += (_, e) => OnDragEffects(e);
        surface.DragOver += (_, e) => OnDragEffects(e);
        surface.DragLeave += (_, _) =>
        {
            DragLeft?.Invoke();
            // Leaving one child for another raises DragLeave too: the drag only ended if no drag event follows soon.
            _dragGone ??= NewDragGoneTimer();
            _dragGone.Stop();
            _dragGone.Start();
        };
        surface.AddHandler(DragDrop.DropEvent, new DragEventHandler((_, e) =>
        {
            _dragGone?.Stop();
            if (!e.Handled && e.Data.GetData(DataFormats.FileDrop) is string[] files)
            {
                e.Handled = true;
                if (_dragAccepted) FilesDropped?.Invoke(files);
            }
            DragEnded?.Invoke();
        }), handledEventsToo: true);
    }

    System.Windows.Threading.DispatcherTimer? _dragGone;
    bool _dragAccepted;

    System.Windows.Threading.DispatcherTimer NewDragGoneTimer()
    {
        var t = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(150) };
        t.Tick += (_, _) => { t.Stop(); DragEnded?.Invoke(); };
        return t;
    }

    void OnEditAction(object sender, RoutedEventArgs e) => Analytics.Track("shell", "toggle_edit", enabled: ((System.Windows.Controls.Primitives.ToggleButton)sender).IsChecked);
    void OnPinAction(object sender, RoutedEventArgs e) => Analytics.Track("shell", "toggle_pin", enabled: ((System.Windows.Controls.Primitives.ToggleButton)sender).IsChecked);

    public nint Hwnd => _hwnd;
    public HwndSource Source => _src;
    public bool IsGameBar => _gameBar;
    public bool HasKeyboard => _kb;
    public nint MonitorHandle { get; private set; }

    public event Action? HoverEntered, HoverLeft, EscPressed, KeyboardFocusLost, DragLeft;
    /// <summary>File drag over the surface (any element): true on an enter, and the dragged paths (empty when the source does not say).
    /// The handler returns whether a drop on an element that does not take it itself goes to <see cref="FilesDropped"/>.</summary>
    public event Func<bool, string[], bool>? FileDragOver;
    public event Action<string[]>? FilesDropped;
    /// <summary>The drag left the window (after a short debounce), was cancelled, or dropped.</summary>
    public event Action? DragEnded;
    /// <summary>The drop screen's place: over the header and the tabs.</summary>
    public Grid DropLayer => DropHost;

    /// <summary>Hides the header and the tabs (laid out, not rendered or announced) while the drop screen covers them.</summary>
    public void CoverPanel(bool cover)
    {
        _covered = cover;
        UpdateSheen();
        SyncParts();
        foreach (UIElement child in PanelLayer.Children)
            if (child != DropHost) child.Visibility = cover ? Visibility.Hidden : Visibility.Visible;
    }

    void OnDragAlive(DragEventArgs e, bool enter, Func<bool, string[], bool> over)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        _dragGone?.Stop();
        var files = e.Data.GetData(DataFormats.FileDrop) as string[] ?? [];
        _dragAccepted = over(enter, files);
    }

    void OnDragEffects(DragEventArgs e)
    {
        if (e.Handled) return;
        e.Effects = _dragAccepted && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy | DragDropEffects.Link : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>Creates the HWND (without showing) and applies the extended styles. Call once, before Show().</summary>
    public void InitHandle()
    {
        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        _src = HwndSource.FromHwnd(_hwnd)!;
        _src.AddHook(WndProc);
        // WS_EX_LAYERED comes from AllowsTransparency; topmost is applied through SetWindowPos (Topmost="True").
        SetExStyle(Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE, 0);
        InitLiquid();
    }

    void SetExStyle(long add, long remove)
    {
        var s = Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, (nint)((s | add) & ~remove));
    }

    nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        switch (msg)
        {
            case Native.WM_DPICHANGED:
            case Native.WM_DISPLAYCHANGE:
                _refresh = default;
                // WPF applies its own suggested rect first; re-anchor afterwards.
                Dispatcher.BeginInvoke(DispatcherPriority.Send, () =>
                {
                    if (msg == Native.WM_DISPLAYCHANGE) DisplaysChanged?.Invoke();
                    if (msg == Native.WM_DISPLAYCHANGE) LiquidDisplaysChanged();
                    Reposition();
                    ReassertTopmost();
                });
                break;
            case Native.WM_MOUSEACTIVATE when !_kb:
                handled = true;
                return 3; // MA_NOACTIVATE
        }
        return 0;
    }

    public void ReassertTopmost() =>
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);

    /// <summary>Re-reads the chosen monitor, then anchors the window on it (see <see cref="Place"/>).</summary>
    public void Reposition()
    {
        _mon = ActiveDisplay?.Invoke() ?? Monitors.Get(_monitorIndex);
        MonitorHandle = _mon.Handle;
        Place();
        if (_reported is not { } was || was.Handle != _mon.Handle || !was.Bounds.Equals(_mon.Bounds) || was.Scale != _mon.Scale)
        {
            _refresh = default; // another display can have another rate
            _reported = _mon;
            MonitorChanged?.Invoke();
        }
    }

    MonitorInfo? _reported;

    /// <summary>The window is on another display now, or its display changed size or scale.</summary>
    internal event Action? MonitorChanged;

    /// <summary>
    /// Anchors the fixed-size window at the top of the monitor (full monitor bounds, physical pixels), centered plus the
    /// sideways offset: the game bar's offsets in game bar mode, the notch offset otherwise. Whatever the monitor edge
    /// prevents is applied as a shift of the surface inside the window, so the pill and the bar can reach the corners.
    /// </summary>
    void Place()
    {
        var m = _mon;
        var s = m.Scale;
        int w = (int)Math.Round(WinW * s), h = (int)Math.Round(WinH * s);
        double ox = _gameBar ? _offX : _notchX, oy = _gameBar ? _offY : 0;
        var center = m.Bounds.Left + m.Bounds.Width / 2.0 + ox * s;
        var x = Math.Clamp((int)Math.Round(center - w / 2.0), m.Bounds.Left, Math.Max(m.Bounds.Left, m.Bounds.Right - w));
        var y = m.Bounds.Top + Math.Clamp((int)Math.Round(oy * s), 0, Math.Max(0, m.Bounds.Height - (int)Math.Round(_gameH * s)));
        _shift = (center - (x + w / 2.0)) / s;
        ClampShift();
        if (Offscreen) { x = -20000; y = 0; }
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, x, y, w, h, Native.SWP_NOACTIVATE);
    }

    /// <summary>The open panel gets less room than the pill, so it stays on screen wherever the pill was.</summary>
    void ClampShift()
    {
        SurfaceShift.X = Fit(_shift, Surface.ActualWidth * SurfaceSquash.ScaleX);
        GlanceShift.X = _gameBar ? 0 : Fit(_shift, Glance.ActualWidth);
        SyncParts();
        SyncLiquid();
    }

    static double Fit(double shift, double width) { var room = Math.Max(0, (WinW - width) / 2); return Math.Clamp(shift, -room, room); }

    /// <summary>The surface's settled rectangle in window DIPs, as the pill or as the open panel, whichever is shown now.</summary>
    internal Rect SettledFrame(bool open)
    {
        double w = open ? PanelW : _pillW, h = open ? PanelH : CollapsedH;
        return new Rect((Root.ActualWidth - w) / 2 + Fit(_shift, w), 0, w, h);
    }

    // ---------- all displays (AllDisplays) ----------

    /// <summary>The display to use instead of the chosen monitor, when there is one.</summary>
    internal Func<MonitorInfo?>? ActiveDisplay { get; set; }
    /// <summary>Displays came, went or were rearranged; raised before the window is placed again.</summary>
    internal event Action? DisplaysChanged;
    internal double PillWidth => _pillW;
    internal bool IsCloaked { get; private set; }
    /// <summary>Out of sight and without input, but still drawn.</summary>
    internal void Cloak(bool on) { IsCloaked = on; Sheen.Park(on); Native.Cloak(_hwnd, on); _liquidHost?.Cloak(on); RunLiquid(); }

    /// <summary>Moves the window to the active display as the collapsed pill, without motion. <paramref name="keepPanel"/> leaves the panel
    /// in place but transparent, so it keeps its focus and state for the open that follows.</summary>
    internal void MoveCollapsed(double pillWidth, bool keepPanel)
    {
        StopAnimation();
        Surface.BeginAnimation(WidthProperty, null);
        PanelLayer.BeginAnimation(OpacityProperty, null);
        PillLayer.BeginAnimation(OpacityProperty, null);
        _pillW = pillWidth;
        _from = _to = 0;
        PillLayer.Visibility = Visibility.Visible;
        PanelLayer.Visibility = Light.Visibility = keepPanel ? Visibility.Visible : Visibility.Collapsed;
        Light.Point(null);
        Apply(0);
        // Another scale: move first, so the size Windows suggests for it is the right one (with both at once it scales the new size again).
        _mon = ActiveDisplay?.Invoke() ?? Monitors.Get(_monitorIndex);
        if (_mon.Scale != VisualTreeHelper.GetDpi(this).DpiScaleX)
        {
            Native.SetWindowPos(_hwnd, 0, _mon.Bounds.Left, _mon.Bounds.Top, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
            if (!keepPanel) WarmUpPanel(); // its layout at the new scale must not eat the open animation
        }
        Reposition();
    }

    public void SetMonitor(int index) { _monitorIndex = index; Reposition(); }

    // ---------- sideways offset (NotchNudge) ----------

    /// <summary>Monitor scale (physical pixels per DIP).</summary>
    public double Scale => _mon.Scale;

    /// <summary>The monitor's full bounds, in physical pixels.</summary>
    internal RECT MonitorBounds => _mon.Bounds;

    /// <summary>Horizontal center of the monitor, in physical pixels.</summary>
    public double CenterPx => _mon.Bounds.Left + _mon.Bounds.Width / 2.0;

    /// <summary>The farthest the collapsed pill can go from the monitor center, in DIPs.</summary>
    public double MaxNotchX => Math.Max(0, (_mon.Bounds.Width / _mon.Scale - _pillW) / 2);

    /// <summary>Moves the notch sideways (DIPs from the monitor center; beyond <see cref="MaxNotchX"/> means flush with that edge).
    /// <paramref name="squash"/> stretches the pill horizontally (1 = none).</summary>
    public void SetNotchX(double x, double squash = 1)
    {
        Sheen.Push(x - _notchX);
        _notchX = x;
        SurfaceSquash.ScaleX = squash;
        SurfaceSquash.ScaleY = 1 / squash;
        if (!_gameBar) Place();
    }

    /// <summary>True when the pointer is over the pill/panel right now (asks the OS: WPF hover state is stale after a drag).</summary>
    public bool IsPointerOver()
    {
        if (!Native.GetCursorPos(out var pt) || !IsVisible) return false;
        var p = Surface.PointFromScreen(new Point(pt.X, pt.Y));
        return p.X >= 0 && p.Y >= 0 && p.X < Surface.ActualWidth && p.Y < Surface.ActualHeight;
    }

    // ---------- keyboard focus (WS_EX_NOACTIVATE toggle) ----------

    /// <summary>Makes the window activatable and takes the foreground so text input and Esc work.</summary>
    public void EnableKeyboard()
    {
        if (_kb) return;
        _kb = true;
        var fg = Native.GetForegroundWindow();
        _prevForeground = fg == _hwnd ? 0 : fg;
        SetExStyle(0, Native.WS_EX_NOACTIVATE);
        Native.SetForegroundWindow(_hwnd);
        Activate();
    }

    /// <summary>Back to non-activating. If we still own the foreground, hand it back to the app that had it.</summary>
    public void DisableKeyboard()
    {
        if (!_kb) return;
        _kb = false;
        SetExStyle(Native.WS_EX_NOACTIVATE, 0);
        if (_prevForeground != 0 && Native.GetForegroundWindow() == _hwnd && Native.IsWindowVisible(_prevForeground))
            Native.SetForegroundWindow(_prevForeground);
        _prevForeground = 0;
    }

    public void SetClickThrough(bool on)
    {
        if (on) SetExStyle(Native.WS_EX_TRANSPARENT, 0);
        else SetExStyle(0, Native.WS_EX_TRANSPARENT);
    }

    // ---------- pill sizing ----------

    double MeasurePill() => MeasurePill(PillLayer);

    internal static double MeasurePill(UIElement layer)
    {
        layer.Measure(new Size(double.PositiveInfinity, PillH));
        return Math.Min(Math.Ceiling(layer.DesiredSize.Width / 4) * 4 + 2, WinW - 2);
    }

    /// <summary>Call once after the DataContext is set.</summary>
    public void InitPill()
    {
        _pillW = MeasurePill();
        Surface.Width = _pillW;
    }

    /// <summary>Data behind the pill changed: re-measure once (coalesced) and grow/shrink the pill with hysteresis.
    /// <paramref name="exact"/> skips the hysteresis (the peek ended: back to the segments' own width).</summary>
    public void InvalidatePill(bool exact = false)
    {
        _pillExact |= exact;
        if (_pillDirty || _gameBar) return;
        _pillDirty = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            _pillDirty = false;
            if (_gameBar || _open > 0 || _animating) return;
            var w = MeasurePill();
            if (w > _pillW || w < _pillW - 24 || (_pillExact && w != _pillW)) { _pillW = w; SetCollapsedWidth(w, true); PillResized?.Invoke(); }
            _pillExact = false;
        });
    }

    /// <summary>Shows one line in place of the pill segments (<paramref name="content"/> set), or the segments again (null).</summary>
    public void ShowPeek(PeekContent? content)
    {
        var on = content is not null;
        if (on)
        {
            PeekLine.Show(content!, appearing: PeekStrip.Visibility != Visibility.Visible);
            // Always a bit wider than the pill was, however full it is, so the change catches the eye.
            if (PeekStrip.Visibility != Visibility.Visible) PeekStrip.MinWidth = PeekWidth(PillStrip.ActualWidth);
            if (PeekStrip.Visibility != Visibility.Visible) FadeIn(PeekStrip, 180);
        }
        PeekStrip.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        PillStrip.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        InvalidatePill(exact: !on);
        UpdateTuck(); // a peek shows at full height, then the pill tucks again
    }

    internal static double PeekWidth(double pill) => Math.Clamp(pill + 48, 200, PanelW - 60);

    void SetCollapsedWidth(double w, bool animate)
    {
        var from = Surface.ActualWidth;
        Surface.Width = w;
        if (animate && Motion.Enabled && from > 0 && Math.Abs(from - w) > 1)
            Surface.BeginAnimation(WidthProperty, new DoubleAnimation(from, w, TimeSpan.FromMilliseconds(200))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }

    /// <summary>Lays out the hidden panel (every tab, see ShellController) once so no open or tab switch pays a first layout pass.</summary>
    public void WarmUpPanel()
    {
        PanelLayer.Visibility = Visibility.Visible;
        PanelLayer.Opacity = 0;
        PanelLayer.Measure(new Size(PanelW, PanelH));
        PanelLayer.Arrange(new Rect(0, 0, PanelW, PanelH));
        PanelLayer.Visibility = Visibility.Collapsed;
    }

    // ---------- tab indicator ----------

    public void MoveTabIndicator(int index, bool animate) => MoveTabIndicator(index * (TabW + TabGap), animate);

    public void MoveTabIndicator(double x, bool animate)
    {
        TabIndicatorShift.BeginAnimation(TranslateTransform.XProperty, null);
        var from = TabIndicatorShift.X;
        TabIndicatorShift.X = x;
        if (animate && Motion.Enabled && _open > 0 && Math.Abs(from - x) > 0.5)
            TabIndicatorShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(from, x, TimeSpan.FromMilliseconds(220))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }

    // ---------- open / close animation ----------

    public void SetOpen(bool open, bool animate = true)
    {
        if (_gameBar) return;
        Surface.BeginAnimation(WidthProperty, null);
        if (open) PanelLayer.Visibility = Light.Visibility = Visibility.Visible;
        else
        {
            PillLayer.Visibility = Visibility.Visible;
            _pillW = MeasurePill();
            Light.Point(null);
        }
        _from = _open;
        _to = open ? 1 : 0;
        if (_from == 0) _spotsStale = true; // what is in the panel can have changed since it was last open
        // A keyboard shortcut opens and closes at once; reduced motion snaps the shape and fades in what arrives.
        if (!animate || Motion.Instant || !Motion.Enabled)
        {
            StopAnimation(); Apply(_to); Finish();
            // A reduced-motion fade still running from the other direction must not outlast an instant change.
            PanelLayer.BeginAnimation(OpacityProperty, null); PillLayer.BeginAnimation(OpacityProperty, null);
            if (animate && !Motion.Instant) FadeIn(open ? PanelLayer : PillLayer, 120);
            return;
        }
        _durMs = (open ? OpenMs : CloseMs) * Math.Max(0.35, Math.Abs(_to - _from));
        Sheen.Splash();
        _clock.Restart(Refresh);
        SyncLiquid(); // it follows from the first frame on
        if (!_animating) { _animating = true; CompositionTarget.Rendering += OnRendering; }
    }

    void StopAnimation()
    {
        if (!_animating) return;
        _animating = false;
        CompositionTarget.Rendering -= OnRendering;
        StopBeat();
    }

    void OnRendering(object? s, EventArgs e)
    {
        var rt = ((RenderingEventArgs)e).RenderingTime;
        Beat();
        if (rt == _lastFrame) return; // same frame: nothing new to draw
        _lastFrame = rt;
        FollowLiquid(rt);
        var p = Clamp01(_clock.At(rt) / _durMs);
        var eased = _to > _from ? EaseOutBack(p) : EaseOutCubic(p);
        Apply(_from + (_to - _from) * eased);
        if (p >= 1) { StopAnimation(); Apply(_to); Finish(); }
    }

    // Gentle spring on open (about 3% overshoot), quick settle on close.
    static double EaseOutBack(double p) { const double c1 = 0.7, c3 = c1 + 1; var q = p - 1; return 1 + c3 * q * q * q + c1 * q * q; }
    static double EaseOutCubic(double p) { var q = 1 - p; return 1 - q * q * q; }
    static double Lerp(double a, double b, double t) => a + (b - a) * t;
    static double Clamp01(double v) => Math.Clamp(v, 0, 1);

    /// <summary>o: 0 = pill, 1 = full panel (may overshoot slightly for the spring feel).</summary>
    void Apply(double o)
    {
        _open = o;
        Surface.Width = Math.Min(Lerp(_pillW, PanelW, o), WinW - 2);
        Surface.Height = Math.Min(Lerp(CollapsedH, PanelH, o), WinH - 4);
        var r = Math.Max(0, Lerp(CollapsedR, PanelR, Clamp01(o)));
        Surface.CornerRadius = new CornerRadius(0, 0, r, r);
        Light.Radius = Sheen.BottomRadius = r;
        UpdateSheen();
        PillLayer.Opacity = (1 - Clamp01(o / 0.3)) * (1 - _tuck);
        var po = Clamp01((o - 0.3) / 0.55);
        PanelLayer.Opacity = Light.Opacity = po; // the glow arrives and leaves with the panel: the collapsed pill has none
        PanelShift.Y = (1 - po) * -8;
        CutPanel(r);
        ClampShift();
    }

    readonly RectangleGeometry _panelCut = new();

    /// <summary>Ends what is in the panel at the surface's round lower corners, inside its outline: a border cuts its content along straight edges only.</summary>
    void CutPanel(double radius)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        double side = Math.Round(dpi.DpiScaleX) / dpi.DpiScaleX, below = Math.Round(dpi.DpiScaleY) / dpi.DpiScaleY; // the outline, on whole pixels as the border draws it
        var w = Math.Max(0, Surface.Width - 2 * side);
        var bottom = Surface.Height - below - PanelShift.Y;
        // From above the panel, so only the lower corners are round.
        _panelCut.Rect = new Rect((PanelW - w) / 2, -PanelR, w, Math.Max(0, bottom + PanelR));
        _panelCut.RadiusX = _panelCut.RadiusY = Math.Max(0, radius - side);
        PanelLayer.Clip ??= _panelCut;
    }

    void Finish()
    {
        _open = _to;
        if (_to == 0)
        {
            PanelLayer.Visibility = Light.Visibility = Visibility.Collapsed;
            PillLayer.Opacity = 1 - _tuck;
            Surface.Width = _pillW;
            if (PeekStrip.Visibility == Visibility.Visible) InvalidatePill(); // a peek that began during the close: re-measure was skipped
        }
        else
        {
            PillLayer.Visibility = Visibility.Collapsed;
            PanelLayer.Opacity = 1;
            PanelShift.Y = 0;
            CutPanel(PanelR);
        }
        SyncParts();
    }

    // ---------- tucked line (making room for tabs and the thin line, spec/notch-position.md) ----------

    // 0 = the pill, 1 = the tucked line. Tweened by its own Rendering hook, which exists only while the height changes.
    double _tuck, _tuckFrom, _tuckTo;
    bool _tuckWanted, _tuckAnimating;
    TimeSpan _tuckFrame;

    /// <summary>The collapsed surface's height and bottom corner radius now: the pill, the tucked line or between them.</summary>
    double CollapsedH => Lerp(PillH, TuckH, _tuck);
    double CollapsedR => Lerp(PillR, TuckH / 2, _tuck);

    /// <summary>The pill is tucked into a line (it may still show at full height for a peek).</summary>
    internal bool Tucked => _tuckWanted;
    /// <summary>The pill changed width while collapsed.</summary>
    internal event Action? PillResized;

    /// <summary>Tucks the pill into a thin line at the top edge, or brings it back.</summary>
    internal void SetTucked(bool on)
    {
        if (_tuckWanted == on) return;
        _tuckWanted = on;
        UpdateTuck();
    }

    void UpdateTuck()
    {
        var to = _tuckWanted && PeekStrip.Visibility != Visibility.Visible ? 1.0 : 0.0;
        if (_tuckAnimating ? _tuckTo == to : _tuck == to) return;
        // Only the collapsed pill shows it: the open panel or the game bar just takes the new value for later.
        if (!Motion.Enabled || _open > 0 || _animating || _gameBar || !IsVisible)
        {
            StopTuck();
            _tuck = to;
            ApplyTuck();
            return;
        }
        _tuckFrom = _tuck;
        _tuckTo = to;
        _tuckClock.Restart(Refresh);
        if (!_tuckAnimating) { _tuckAnimating = true; CompositionTarget.Rendering += OnTuckFrame; }
    }

    void OnTuckFrame(object? s, EventArgs e)
    {
        var rt = ((RenderingEventArgs)e).RenderingTime;
        if (rt == _tuckFrame) return;
        _tuckFrame = rt;
        FollowLiquid(rt);
        var p = Clamp01(_tuckClock.At(rt) / TuckMs);
        _tuck = _tuckFrom + (_tuckTo - _tuckFrom) * EaseOutCubic(p);
        if (p >= 1) { _tuck = _tuckTo; StopTuck(); }
        ApplyTuck();
    }

    void StopTuck()
    {
        if (!_tuckAnimating) return;
        _tuckAnimating = false;
        CompositionTarget.Rendering -= OnTuckFrame;
    }

    void ApplyTuck()
    {
        // The glance strip hides with the pill's content: transparent pixels let clicks through to the tabs.
        Glance.Opacity = 1 - _tuck;
        Glance.IsHitTestVisible = _tuck < 0.01;
        if (_open > 0 || _animating || _gameBar) { SyncParts(); SyncLiquid(); return; }
        Surface.Height = CollapsedH;
        var r = CollapsedR;
        Surface.CornerRadius = new CornerRadius(0, 0, r, r);
        Sheen.BottomRadius = r;
        UpdateSheen();
        PillLayer.Opacity = 1 - _tuck;
        SyncParts();
        SyncLiquid();
    }

    bool _covered;

    /// <summary>A glass style's reflection (spec/themes.md, Glass): wash and highlight lighter on the collapsed pill than on the panel, none on the thin
    /// line, the game bar or under the drop screen. The catchlights and the bevel stay.</summary>
    void UpdateSheen()
    {
        var open = Clamp01(_open);
        Sheen.Collapsed = 1 - open;
        Sheen.Reflect = _gameBar || _covered ? 0 : Math.Max(open, 1 - _tuck);
    }

    // ---------- game bar ----------

    public void EnterGameBar()
    {
        StopAnimation();
        Surface.BeginAnimation(WidthProperty, null);
        _open = 0; _to = 0; _gameBar = true;
        PanelLayer.Visibility = Light.Visibility = Visibility.Collapsed;
        Light.Point(null);
        PillLayer.Visibility = Visibility.Collapsed;
        GameBarHost.Visibility = Visibility.Visible;
        UpdateLiquid(); // a game is on: no capture, and the game bar stays opaque
        ApplyGameLayout();
    }

    public void ExitGameBar()
    {
        _gameBar = false;
        (Sheen.Closed, Sheen.TopRadius) = (false, 0);
        GameBarHost.Visibility = Visibility.Collapsed;
        PillLayer.Visibility = Visibility.Visible;
        PillLayer.Opacity = 1 - _tuck;
        Surface.Height = CollapsedH;
        Surface.CornerRadius = new CornerRadius(0, 0, CollapsedR, CollapsedR);
        Sheen.BottomRadius = CollapsedR;
        UpdateSheen();
        _pillW = MeasurePill();
        Surface.Width = _pillW;
        Fade(1);
        UpdateLiquid();
        Reposition();
    }

    public void SetGameBarView(UIElement? view) { GameBarHost.Content = view; }

    public void SetGameBarLayout(double height, double opacity, double offX, double offY)
    {
        _gameH = Math.Max(12, height); _gameOpacity = Math.Clamp(opacity, 0.1, 1); _offX = offX; _offY = offY;
        if (_gameBar) ApplyGameLayout();
    }

    void ApplyGameLayout()
    {
        Surface.Width = double.NaN;
        Surface.Height = _gameH;
        var r = Math.Min(_gameH / 2, 12);
        // Away from the top edge the bar is a free-floating capsule: round all corners.
        Surface.CornerRadius = _offY > 0 ? new CornerRadius(r) : new CornerRadius(0, 0, r, r);
        Surface.BorderThickness = _offY > 0 ? new Thickness(1) : new Thickness(1, 0, 1, 1);
        // The game bar has the rim, catchlights and bevel, but no reflection.
        (Sheen.Closed, Sheen.TopRadius, Sheen.BottomRadius) = (_offY > 0, _offY > 0 ? r : 0, r);
        UpdateSheen();
        Fade(_gameOpacity);
        Reposition();
    }

    void Fade(double to)
    {
        if (!_gameBar) Surface.BorderThickness = new Thickness(1, 0, 1, 1);
        var from = Surface.Opacity;
        Surface.Opacity = to;
        if (Math.Abs(from - to) > 0.01)
            Surface.BeginAnimation(OpacityProperty, new DoubleAnimation(from, to, Motion.Fade(150)) { FillBehavior = FillBehavior.Stop });
    }

    /// <summary>Fades an element in from transparent: <paramref name="ms"/> with motion, 120 ms with reduced motion.</summary>
    static void FadeIn(UIElement e, int ms) => e.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.Fade(ms)) { FillBehavior = FillBehavior.Stop });

    // ---------- snapshot support (dev tool, see Snapshot.cs) ----------

    /// <summary>Snapshot mode: keep the window off every monitor (a smoke run brings it back for its checks, then calls <see cref="Reposition"/>).</summary>
    internal bool Offscreen { get; set; }
    internal FrameworkElement RootElement => Root;
    /// <summary>The open or close animation is running (the debug channel waits for it).</summary>
    internal bool IsAnimating => _animating;
    /// <summary>A glass style's glow and pointer light (for checks).</summary>
    internal Theme.GlassLight GlassLight => Light;
    /// <summary>A glass style's reflection and edges on the surface and on the glance strip (for checks).</summary>
    internal Theme.GlassSheen GlassSheen => Sheen;
    internal Theme.GlassSheen GlanceGlassSheen => GlanceSheen;
}
