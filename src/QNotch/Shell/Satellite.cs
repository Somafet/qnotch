using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using QNotch.Core;
using QNotch.Interop;
using QNotch.Modules;
using QNotch.Theme;

namespace QNotch.Shell;

/// <summary>
/// The collapsed pill on one display (spec/all-displays.md): the same segments, glance strip and peek as the notch window, no panel. There is one
/// per display, and the one on the active display is parked: cloaked under the notch window, kept drawn, so the two can trade places between two
/// frames.
/// </summary>
internal sealed class Satellite : Window
{
    // The window follows the content in steps, so a changing digit never resizes it. A multiple of 16 DIPs lands on whole pixels at every scale.
    const double Step = 64, GlanceY = 44, GlanceH = 24;

    /// <summary>Sideways offset from the display's center, like <see cref="NotchWindow.SetNotchX"/>.</summary>
    static readonly DependencyProperty XProperty = DependencyProperty.Register(nameof(X), typeof(double), typeof(Satellite), new(0.0, (d, _) => ((Satellite)d).Place()));

    readonly NotchWindow _main;
    readonly SegmentStrips _strips;
    readonly StackPanel _pill = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 0, 18, 1), VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel _glanceStrip = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly Grid _pillLayer = new() { Height = NotchWindow.PillH, MinWidth = 96, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
    readonly Border _glance = new()
    {
        Height = GlanceH, Margin = new Thickness(0, GlanceY, 0, 0), Padding = new Thickness(10, 0, 12, 0), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1),
        VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed,
    };
    readonly TranslateTransform _surfaceShift = new(), _glanceShift = new();
    readonly Fling _fling = new();
    nint _hwnd;
    bool _dirty, _exact, _pressed, _armed, _dragging;
    DoubleAnimation? _slide;
    double _width, _grabPx, _grabX, _velocity;
    int _number;
    Border? _peek;
    TextBlock? _peekGlyph, _peekText;

    public Satellite(NotchWindow main, MonitorInfo display, Registry<SegmentDescriptor> segments, WindowsPresentationSettings presentation)
    {
        _main = main;
        Display = display;
        Title = "QNotch pill";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = ShowActivated = false;
        Topmost = UseLayoutRounding = SnapsToDevicePixels = true;
        ResizeMode = ResizeMode.NoResize;
        FontFamily = main.FontFamily;
        FontSize = main.FontSize;
        SetResourceReference(ForegroundProperty, "TextPrimaryBrush");
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        Typography.SetNumeralAlignment(this, FontNumeralAlignment.Tabular);

        Surface = new PressableBorder(() => Pressed?.Invoke(this))
        {
            Height = NotchWindow.PillH, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, ClipToBounds = true, AllowDrop = true,
            BorderThickness = new Thickness(1, 0, 1, 1), CornerRadius = new CornerRadius(0, 0, NotchWindow.PillR, NotchWindow.PillR),
            Child = _pillLayer, RenderTransform = _surfaceShift,
        };
        AutomationProperties.SetName(Surface, "QNotch");
        _pillLayer.Children.Add(_pill);
        _glance.Child = _glanceStrip;
        _glance.RenderTransform = _glanceShift;
        foreach (var part in new[] { Surface, _glance })
        {
            part.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            part.SetResourceReference(Border.BorderBrushProperty, "StrokeBrush");
            part.MouseEnter += (_, _) => { if (_slide is null) Hovered?.Invoke(this, true); }; // the pill sliding under a resting pointer is not a hover
            part.MouseLeave += (_, _) => { _pressed = false; Hovered?.Invoke(this, false); };
        }
        Surface.MouseLeftButtonDown += OnDown;
        Surface.MouseMove += OnMove;
        Surface.MouseLeftButtonUp += (_, e) =>
        {
            if (!_armed) return;
            e.Handled = true;
            var dragged = _dragging;
            Surface.ReleaseMouseCapture(); // the drop runs from LostMouseCapture
            if (!dragged) Clicked?.Invoke(this);
        };
        Surface.LostMouseCapture += (_, _) => Release();
        // The glance strip opens on a click too: a press and its release on it.
        _glance.MouseLeftButtonDown += (_, e) => _pressed = !e.Handled;
        _glance.MouseLeftButtonUp += (_, e) =>
        {
            if (!_pressed || e.Handled) return;
            _pressed = false;
            e.Handled = true;
            Clicked?.Invoke(this);
        };
        Content = new Grid { Children = { Surface, _glance } };

        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        HwndSource.FromHwnd(_hwnd)!.AddHook(WndProc);
        Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, (nint)(Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE));
        _strips = new SegmentStrips(segments, presentation, _pill, _glanceStrip, any =>
        {
            _glance.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            Invalidate();
        });
        _pill.SizeChanged += (_, _) => Invalidate();
        _glance.SizeChanged += (_, _) => Place();
        SetWidth(NotchWindow.MeasurePill(_pillLayer), animate: false);
    }

    public Border Surface { get; }
    public MonitorInfo Display { get; private set; }
    /// <summary>1-based place among the connected displays; the AutomationId is <c>pill-n</c>.</summary>
    public int Number { get => _number; set { _number = value; AutomationProperties.SetAutomationId(Surface, $"pill-{value}"); } }
    /// <summary>The pill's settled width, in DIPs.</summary>
    public double PillWidth => _width;
    public double X { get => (double)GetValue(XProperty); set { _slide = null; SetValue(XProperty, value); BeginAnimation(XProperty, null); } }
    /// <summary>The app last in front on this display (NotchNudge): whose spot the pill keeps with a spot per app.</summary>
    public string App { get; set; } = "";
    /// <summary>Cloaked: out of sight, without input and not in the accessibility tree.</summary>
    public bool Parked { get; private set; }

    /// <summary>The pill is pressed or being dragged.</summary>
    public bool IsHeld => _armed;

    /// <summary>The pointer is over the pill or its glance strip (true), or left it.</summary>
    public event Action<Satellite, bool>? Hovered;
    public event Action<Satellite>? Clicked;
    /// <summary>Pressed by assistive technology.</summary>
    public event Action<Satellite>? Pressed;
    /// <summary>The pill is pressed or dragged (true), or no longer.</summary>
    public event Action<bool>? Held;
    /// <summary>The pill was dragged to this spot, or double-clicked (0).</summary>
    public event Action<Satellite, double>? Dropped;

    nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        switch (msg)
        {
            case Native.WM_DPICHANGED: // WPF applies its own suggested rect first; re-anchor afterwards.
                Dispatcher.BeginInvoke(DispatcherPriority.Send, () => Place(Monitors.Find(Display.Device) ?? Display));
                break;
            case Native.WM_MOUSEACTIVATE:
                handled = true;
                return 3; // MA_NOACTIVATE
        }
        return 0;
    }

    /// <summary>Hides or shows the pill between two frames; it stays drawn while parked.</summary>
    public void Park(bool on)
    {
        if (on == Parked) return;
        Parked = on;
        Native.Cloak(_hwnd, on);
        UIElementAutomationPeer.FromElement(this)?.ResetChildrenCache();
    }

    public void Place(MonitorInfo display) { Display = display; Place(); }

    /// <summary>Anchors the window at the top of its display, around the pill and the glance strip, just under the notch window.</summary>
    public void Place()
    {
        if (_hwnd == 0) return;
        var (b, s) = (Display.Bounds, Display.Scale);
        var glance = _glance.Visibility == Visibility.Visible ? _glance.ActualWidth : 0;
        var width = Math.Ceiling(Math.Max(Math.Max(_width, Surface.ActualWidth), glance) / Step) * Step;
        int w = (int)Math.Round(width * s), h = (int)Math.Round((glance > 0 ? GlanceY + GlanceH : NotchWindow.PillH) * s);
        var center = b.Left + b.Width / 2.0 + X * s;
        var x = Math.Clamp((int)Math.Round(center - w / 2.0), b.Left, Math.Max(b.Left, b.Right - w));
        var shift = (center - (x + w / 2.0)) / s;
        double Fit(double content) { var room = Math.Max(0, (width - content) / 2); return Math.Clamp(shift, -room, room); }
        _surfaceShift.X = Fit(_width);
        _glanceShift.X = Fit(glance);
        Native.SetWindowPos(_hwnd, _main.Hwnd, _main.Offscreen ? -20000 : x, b.Top, w, h, Native.SWP_NOACTIVATE);
    }

    /// <summary>The content changed: re-measure once (coalesced), with the notch window's hysteresis.</summary>
    void Invalidate(bool exact = false)
    {
        _exact |= exact;
        if (_dirty) return;
        _dirty = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            _dirty = false;
            var w = NotchWindow.MeasurePill(_pillLayer);
            if (w > _width || w < _width - 24 || (_exact && w != _width)) SetWidth(w, animate: true);
            else Place();
            _exact = false;
        });
    }

    void SetWidth(double w, bool animate)
    {
        var from = Surface.ActualWidth;
        _width = w;
        Surface.Width = w;
        Surface.BeginAnimation(WidthProperty, null);
        if (animate && Motion.Enabled && from > 0 && Math.Abs(from - w) > 1)
        {
            var grow = new DoubleAnimation(from, w, TimeSpan.FromMilliseconds(200)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
            grow.Completed += (_, _) => Place(); // the window keeps the wider size until the pill settled
            Surface.BeginAnimation(WidthProperty, grow);
        }
        Place();
    }

    /// <summary>Shows one line in place of the segments, or the segments again (null), like <see cref="NotchWindow.ShowPeek"/>.</summary>
    public void ShowPeek(string glyph, string? text, string brushKey)
    {
        if (text is null && _peek is null) return;
        if (_peek is null)
        {
            _peekGlyph = UiKit.Glyph("", 14);
            _peekGlyph.VerticalAlignment = VerticalAlignment.Center;
            _peekGlyph.Margin = new Thickness(0, 0, 8, 0);
            _peekText = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 320, TextTrimming = TextTrimming.CharacterEllipsis };
            _peek = new Border
            {
                Margin = new Thickness(20, 0, 22, 1), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed,
                Child = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { _peekGlyph, _peekText } },
            };
            _pillLayer.Children.Add(_peek);
        }
        if (text is not null)
        {
            _peekGlyph!.Text = glyph;
            _peekGlyph.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
            _peekText!.Text = text;
            if (_peek.Visibility != Visibility.Visible)
            {
                _peek.MinWidth = NotchWindow.PeekWidth(_pill.ActualWidth);
                _peek.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.Fade(180)) { FillBehavior = FillBehavior.Stop });
            }
        }
        _peek.Visibility = text is not null ? Visibility.Visible : Visibility.Collapsed;
        _pill.Visibility = text is not null ? Visibility.Collapsed : Visibility.Visible;
        Invalidate(exact: text is null);
    }

    /// <summary>Applies the presentation settings again (Settings, Features).</summary>
    public void Sync() => _strips.Sync();

    // ---------- dragging sideways (see NotchNudge) ----------

    /// <summary>The farthest the pill can go from the display's center, in DIPs.</summary>
    double MaxX => Math.Max(0, (Display.Bounds.Width / Display.Scale - _width) / 2);

    void OnDown(object s, MouseButtonEventArgs e)
    {
        if (e.Handled || !Native.GetCursorPos(out var p)) return;
        e.Handled = true;
        if (e.ClickCount == 2) { Dropped?.Invoke(this, 0); return; }
        _armed = true;
        _grabPx = p.X;
        _grabX = Math.Clamp(X, -MaxX, MaxX);
        Held?.Invoke(true); // no dwell opening under a pressed button
        Surface.CaptureMouse();
    }

    void OnMove(object s, MouseEventArgs e)
    {
        if (!_armed || !Native.GetCursorPos(out var p)) return;
        var dx = (p.X - _grabPx) / Display.Scale;
        if (!_dragging)
        {
            if (Math.Abs(dx) < NotchNudge.Slop) return;
            _dragging = true;
            _fling.Clear();
        }
        X = Math.Clamp(_grabX + dx, -MaxX, MaxX);
        _velocity = _fling.Add(X);
    }

    void Release()
    {
        if (!_armed) return;
        _armed = false;
        Held?.Invoke(false);
        if (!_dragging) return;
        _dragging = false;
        Dropped?.Invoke(this, NotchNudge.Land(X, _velocity, MaxX));
    }

    /// <summary>Slides the pill to <paramref name="x"/> (beyond the farthest spot means flush with that edge).</summary>
    public void Glide(double x)
    {
        var (from, to) = (Math.Clamp(X, -MaxX, MaxX), Math.Clamp(x, -MaxX, MaxX));
        if (!Motion.Enabled || Parked || Math.Abs(from - to) < 1) { X = x; return; }
        // The end spot is set when the slide completes: until its first tick WPF shows the value underneath.
        var slide = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(250)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        slide.Completed += (_, _) => { if (_slide == slide) X = x; };
        _slide = slide;
        BeginAnimation(XProperty, slide);
    }

    protected override void OnClosed(EventArgs e)
    {
        _hwnd = 0;
        _strips.Dispose();
        base.OnClosed(e);
    }

    // ---------- accessibility ----------

    protected override AutomationPeer OnCreateAutomationPeer() => new WindowPeer(this);

    sealed class WindowPeer(Satellite owner) : WindowAutomationPeer(owner)
    {
        protected override bool IsControlElementCore() => !owner.Parked && base.IsControlElementCore();
        protected override bool IsContentElementCore() => !owner.Parked && base.IsContentElementCore();
        protected override List<AutomationPeer>? GetChildrenCore() => owner.Parked ? null : base.GetChildrenCore();
    }

    /// <summary>A border that assistive technology can press.</summary>
    sealed class PressableBorder(Action press) : Border
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        sealed class Peer(PressableBorder owner) : FrameworkElementAutomationPeer(owner), IInvokeProvider
        {
            public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.Invoke ? this : base.GetPattern(pattern);
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
            public void Invoke() => owner.Press();
        }

        void Press() => Dispatcher.BeginInvoke(press);
    }
}
