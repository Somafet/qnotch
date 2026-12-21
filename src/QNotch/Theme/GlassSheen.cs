using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using QNotch.Core;

namespace QNotch.Theme;

/// <summary>
/// A glass style's still light (spec/themes.md, Glass): the reflection over the tint (wash, highlight and satin), the two catchlights on the rim and
/// the lower bevel inside it. It sits under the content inside a surface's border, between the tint and the content, and draws over the whole area
/// inside that border's outline whatever its own layout slot is, with the catchlights on the outline's own pixels.
/// <para>It follows the style's <see cref="ThemeManager.GlassKey"/> unless <see cref="Finish"/> is set. A picture style can show a level
/// in this same space instead. Nothing runs while idle.</para>
/// </summary>
public sealed class GlassSheen : FrameworkElement
{
    /// <summary>Wash and highlight on the collapsed surface and the satellites: this many times their alpha.</summary>
    public const double CollapsedLift = 1.25;
    /// <summary>Width of the lower bevel inside the outline, in DIPs.</summary>
    public const double BevelWidth = 3;
    /// <summary>Stops per smoothstep fade (the contract asks for at least five).</summary>
    const int Steps = 12;

    public static readonly DependencyProperty FinishProperty = DependencyProperty.Register(nameof(Finish), typeof(GlassFinish), typeof(GlassSheen),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GlassSheen)d)._pools = null));

    /// <summary>1 on the collapsed surface and the satellites (wash and highlight at <see cref="CollapsedLift"/>), 0 on the open panel, in between
    /// while it opens and closes.</summary>
    public static readonly DependencyProperty CollapsedProperty = Register(nameof(Collapsed), 1.0);
    /// <summary>How much of the reflection shows: 0 on the thin line, the game bar and under the drop screen. The edges stay.</summary>
    public static readonly DependencyProperty ReflectProperty = Register(nameof(Reflect), 1.0);
    /// <summary>Radii of the surface's outer corners.</summary>
    public static readonly DependencyProperty TopRadiusProperty = Register(nameof(TopRadius), 0.0), BottomRadiusProperty = Register(nameof(BottomRadius), 0.0);
    /// <summary>The outline runs along the top too (the glance strip, a floating game bar, a tile); the notch's top is the display's edge.</summary>
    public static readonly DependencyProperty ClosedProperty = DependencyProperty.Register(nameof(Closed), typeof(bool), typeof(GlassSheen),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    /// <summary>Catchlights and lower bevel; on wherever the light is drawn, off only to look at the reflection on its own.</summary>
    public static readonly DependencyProperty EdgesProperty = DependencyProperty.Register(nameof(Edges), typeof(bool), typeof(GlassSheen),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    static DependencyProperty Register(string name, double value) =>
        DependencyProperty.Register(name, typeof(double), typeof(GlassSheen), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender,
            (d, e) =>
            {
                if (d is GlassSheen { Level: not null } sheen && (e.Property == CollapsedProperty || e.Property == ReflectProperty))
                    sheen.UpdateMotion();
            }));

    /// <summary>Wash and highlight at the collapsed alpha, in relative units: built once per style.</summary>
    (Brush Wash, Brush Highlight)? _pools;

    public GlassSheen()
    {
        IsHitTestVisible = false;
        Focusable = false;
        SetResourceReference(FinishProperty, ThemeManager.GlassKey);
        Loaded += (_, _) => { Watch(Host()); UpdateMotion(); };
        Unloaded += (_, _) => { Watch(null); StopMotion(); };
        IsVisibleChanged += (_, _) => UpdateMotion();
    }

    Border? _host;

    /// <summary>The border it lights: the nearest one around it.</summary>
    Border? Host()
    {
        for (var v = VisualTreeHelper.GetParent(this); v is not null; v = VisualTreeHelper.GetParent(v))
            if (v is Border b) return b;
        return null;
    }

    void Watch(Border? host)
    {
        if (_host == host) return;
        if (_host is not null) _host.SizeChanged -= OnHostSize;
        _host = host;
        if (host is not null) host.SizeChanged += OnHostSize;
        InvalidateVisual();
    }

    void OnHostSize(object? sender, SizeChangedEventArgs e) => InvalidateVisual();

    /// <summary>The area inside the host's outline, in this element's coordinates; its own bounds without a host.</summary>
    internal Rect Area()
    {
        if ((_host ?? Host()) is not { } host || !host.IsAncestorOf(this)) return new Rect(0, 0, ActualWidth, ActualHeight);
        var t = host.BorderThickness;
        var at = host.TransformToDescendant(this).Transform(new Point(t.Left, t.Top));
        return new Rect(at, new Size(Math.Max(0, host.ActualWidth - t.Left - t.Right), Math.Max(0, host.ActualHeight - t.Top - t.Bottom)));
    }

    public GlassFinish? Finish { get => (GlassFinish?)GetValue(FinishProperty); set => SetValue(FinishProperty, value); }
    public double Collapsed { get => (double)GetValue(CollapsedProperty); set => SetValue(CollapsedProperty, value); }
    public double Reflect { get => (double)GetValue(ReflectProperty); set => SetValue(ReflectProperty, value); }
    public double TopRadius { get => (double)GetValue(TopRadiusProperty); set => SetValue(TopRadiusProperty, value); }
    public double BottomRadius { get => (double)GetValue(BottomRadiusProperty); set => SetValue(BottomRadiusProperty, value); }
    public bool Closed { get => (bool)GetValue(ClosedProperty); set => SetValue(ClosedProperty, value); }
    public bool Edges { get => (bool)GetValue(EdgesProperty); set => SetValue(EdgesProperty, value); }

    internal LevelFill? Level
    {
        get;
        set
        {
            if (field == value) return;
            if (field?.Colors != value?.Colors) StopMotion();
            field = value;
            UpdateMotion();
            InvalidateVisual();
        }
    }

    LevelMotion? _motion;
    DispatcherTimer? _frames;
    bool _parked;
    static double Now => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;
    internal bool Moving => _frames?.IsEnabled == true;

    internal void Park(bool parked)
    {
        _parked = parked;
        UpdateMotion();
    }

    internal void Push(double dx)
    {
        if (_motion is null || Motion.Instant || Math.Abs(dx) < .01) return;
        _motion.Push(Now, dx);
        UpdateMotion();
    }

    internal void Splash()
    {
        _motion?.Splash(Now);
        UpdateMotion();
    }

    void StopMotion()
    {
        if (_motion is null) return;
        Motion.Changed -= UpdateMotion;
        Stillness.Changed -= UpdateMotion;
        _frames?.Stop();
        _motion = null;
        InvalidateVisual();
    }

    /// <summary>The water rests: reduced motion, the energy saver, the display off or the session locked.</summary>
    static bool Still => !Motion.Enabled || Stillness.Now;

    void UpdateMotion()
    {
        if (Level is not { } reading || !IsLoaded || !IsVisible || _parked || Reflect <= 0)
        {
            StopMotion();
            return;
        }
        var now = Now;
        if (_motion is null)
        {
            Motion.Changed += UpdateMotion;
            Stillness.Changed += UpdateMotion;
            _motion = new(reading.Fraction);
        }
        if (Still)
        {
            _frames?.Stop();
            _motion = new(reading.Fraction);
            InvalidateVisual();
            return;
        }
        _motion.Aim(now, reading.Fraction);
        if (!_motion.Moving(now, 1 - Collapsed)) return;
        if (_frames is null)
        {
            _frames = new DispatcherTimer(DispatcherPriority.Render, Dispatcher);
            _frames.Tick += (_, _) =>
            {
                var at = Now;
                if (_motion?.Moving(at, 1 - Collapsed) != true || Still) _frames.Stop();
                else if (_motion.Interval(at, 1 - Collapsed) is var next && _frames.Interval != next) _frames.Interval = next;
                InvalidateVisual();
            };
        }
        var interval = _motion.Interval(now, 1 - Collapsed);
        if (_frames.Interval != interval) _frames.Interval = interval;
        _frames.Start();
    }

    // ---------- the contract's numbers ----------

    public static double WashAlpha(GlassFinish g) => 0.20 + 0.40 * g.Sheen / 100.0;
    public static double HighlightAlpha(GlassFinish g) => 0.14 + 0.30 * g.Sheen / 100.0;
    public static double SatinAlpha(GlassFinish g) => 0.08 + 0.20 * g.Sheen / 100.0;
    public static double CatchlightPeak(GlassFinish g) => 0.40 + 0.60 * g.Sheen / 100.0;
    public static double BevelAlpha(GlassFinish g) => 0.10 + 0.25 * g.Sheen / 100.0;
    public static Color BevelColor(GlassFinish g) => ThemeManager.Mix(g.RimEnd, Colors.White, 0.35);

    /// <summary>The fade of every light: <c>1 - smoothstep(0, 1, r)</c>.</summary>
    public static double Fade(double r) { r = Math.Clamp(r, 0, 1); return 1 - r * r * (3 - 2 * r); }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var fill = Level;
        var wave = default(SurfaceWave);
        double? time = null;
        if (Finish is null)
        {
            if (fill is not { } reading || Reflect <= 0) return;
            if (_motion is not null && !Still)
            {
                var now = Now;
                fill = reading with { Fraction = _motion.Fraction(now) };
                wave = _motion.Wave(now, 1 - Collapsed);
                time = now;
            }
            if (fill.Value.Fraction <= 0) return;
        }
        var area = Area();
        if (area.Width <= 0 || area.Height <= 0) return;
        double w = area.Width, h = area.Height;
        var shift = new TranslateTransform(area.X, area.Y);
        shift.Freeze();
        dc.PushTransform(shift);
        if (Finish is { } g) Draw(dc, g, w, h);
        else if (fill is { } level)
        {
            dc.PushClip(Shape(0, 0, w, h, 0, Math.Max(0, BottomRadius - 1)));
            dc.PushOpacity(Math.Clamp(Reflect, 0, 1));
            level.Draw(dc, w, h, wave, time, pill: Collapsed >= 0.5);
            dc.Pop();
            dc.Pop();
        }
        dc.Pop();
    }

    void Draw(DrawingContext dc, GlassFinish g, double w, double h)
    {
        var closed = Closed;
        double top = closed ? 1 : 0; // the outline's width above this element
        double rt = closed ? TopRadius : 0, rb = BottomRadius;
        var fill = Shape(0, 0, w, h, Math.Max(0, rt - 1), Math.Max(0, rb - 1));

        // The reflection, in the order of the contract, with ordinary source-over.
        var reflect = Math.Clamp(Reflect, 0, 1);
        if (reflect > 0)
        {
            _pools ??= Pools(g);
            var lift = (1 + (CollapsedLift - 1) * Math.Clamp(Collapsed, 0, 1)) / CollapsedLift;
            dc.PushOpacity(reflect * lift);
            dc.DrawGeometry(_pools.Value.Wash, null, fill);
            dc.DrawGeometry(_pools.Value.Highlight, null, fill);
            dc.Pop();
            dc.PushOpacity(reflect);
            dc.DrawGeometry(Satin(g, w, h), null, fill);
            dc.Pop();
        }

        if (!Edges) return;

        // The lower bevel: 3 wide inside the bottom of the outline; a vertical fade, so along the corners it thins out and is gone where they turn up.
        var bevel = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, h), EndPoint = new Point(0, h - BevelWidth) };
        var bc = BevelColor(g);
        bevel.GradientStops.Add(new GradientStop(Color.FromArgb(Byte(BevelAlpha(g)), bc.R, bc.G, bc.B), 0));
        bevel.GradientStops.Add(new GradientStop(Color.FromArgb(0, bc.R, bc.G, bc.B), 1));
        bevel.Freeze();
        dc.DrawGeometry(bevel, null, fill);

        // The catchlights, on the rim's own pixels: the outline's centerline is half a DIP outside this element.
        var outline = Outline(-0.5, closed ? -0.5 : 0, w + 0.5, h + 0.5, Math.Max(0, rt - 0.5), Math.Max(0, rb - 0.5), closed);
        double height = h + 1 + top, reach = Math.Min(32, 0.5 * height), a = ThemeManager.RimAlpha(g);
        Color RimAt(double y) => Lerp(g.RimStart, g.RimEnd, Math.Clamp((y + top) / height, 0, 1));
        var tl = Corner(-0.5, closed ? -0.5 : 0, Math.Max(0, rt - 0.5), -1, -1);
        var br = Corner(w + 0.5, h + 0.5, Math.Max(0, rb - 0.5), 1, 1);
        foreach (var (at, strength, toward) in new[] { (tl, 1.0, Colors.White), (br, 0.6, ThemeManager.Mix(g.RimEnd, Colors.White, 0.6)) })
        {
            var pen = new Pen(Catchlight(at, reach, CatchlightPeak(g) * strength, RimAt(at.Y), a, toward), 1);
            pen.Freeze();
            dc.DrawGeometry(null, pen, outline);
        }
    }

    /// <summary>Over the rim (its color at alpha <paramref name="a"/>), a layer at alpha <c>f</c> in <c>a × T + (1 - a) × mix(rim, T, f)</c> gives exactly the
    /// rim mixed toward <paramref name="toward"/> by <c>f</c> at alpha <c>a + (1 - a) × f</c>, whatever is under it.</summary>
    static RadialGradientBrush Catchlight(Point at, double reach, double peak, Color rim, double a, Color toward)
    {
        var b = new RadialGradientBrush { MappingMode = BrushMappingMode.Absolute, Center = at, GradientOrigin = at, RadiusX = reach, RadiusY = reach };
        for (var i = 0; i <= Steps; i++)
        {
            var d = (double)i / Steps;
            var f = peak * (1 - d) * (1 - d);
            var mixed = Lerp(rim, toward, f);
            var c = Lerp(mixed, toward, a);
            b.GradientStops.Add(new GradientStop(Color.FromArgb(Byte(f), c.R, c.G, c.B), d));
        }
        b.Freeze();
        return b;
    }

    /// <summary>Wash and highlight, at the collapsed alpha (the open panel pushes them down by <see cref="CollapsedLift"/>).</summary>
    static (Brush, Brush) Pools(GlassFinish g)
    {
        RadialGradientBrush Pool(Color c, double alpha, double cx, double cy, double rx, double ry)
        {
            var b = new RadialGradientBrush { Center = new Point(cx, cy), GradientOrigin = new Point(cx, cy), RadiusX = rx, RadiusY = ry };
            for (var i = 0; i <= Steps; i++)
            {
                var r = (double)i / Steps;
                b.GradientStops.Add(new GradientStop(Color.FromArgb(Byte(alpha * Fade(r)), c.R, c.G, c.B), r));
            }
            b.Freeze();
            return b;
        }
        return (Pool(ThemeManager.Bounded(g.RimStart), CollapsedLift * WashAlpha(g), 0.15, 0, 0.60, 1.10),
                Pool(ThemeManager.Bounded(g.RimEnd), CollapsedLift * HighlightAlpha(g), 0.86, 0.30, 0.32, 0.90));
    }

    /// <summary>The satin: a band through (0.40 w, 0.50 h) rising to the right at 60°, 0.12 w wide. Its angle is on screen, so it is laid out in DIPs.</summary>
    static LinearGradientBrush Satin(GlassFinish g, double w, double h)
    {
        // Across the band: perpendicular to its direction (cos 60°, -sin 60°).
        var across = new Vector(Math.Sin(Math.PI / 3), Math.Cos(Math.PI / 3)) * (0.06 * w);
        var center = new Point(0.40 * w, 0.50 * h);
        var b = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = center - across, EndPoint = center + across };
        var c = ThemeManager.Bounded(g.RimStart);
        var alpha = SatinAlpha(g);
        for (var i = 0; i <= 2 * Steps; i++)
        {
            var u = (double)i / (2 * Steps);
            b.GradientStops.Add(new GradientStop(Color.FromArgb(Byte(alpha * Fade(Math.Abs(2 * u - 1))), c.R, c.G, c.B), u));
        }
        b.Freeze();
        return b;
    }

    /// <summary>The point of a corner's arc nearest the bounds' corner (dx, dy pointing out of the shape); the corner itself without a radius.</summary>
    static Point Corner(double x, double y, double r, int dx, int dy) =>
        new(x - dx * r + dx * r * Math.Sqrt(0.5), y - dy * r + dy * r * Math.Sqrt(0.5));

    /// <summary>A filled rectangle with top corners <paramref name="rt"/> and bottom corners <paramref name="rb"/>.</summary>
    static StreamGeometry Shape(double left, double top, double right, double bottom, double rt, double rb, bool stroked = false)
    {
        var half = Math.Max(0, Math.Min((right - left) / 2, (bottom - top) / 2));
        rt = Math.Min(rt, half);
        rb = Math.Min(rb, half);
        var path = new StreamGeometry();
        using (var c = path.Open())
        {
            c.BeginFigure(new Point(left + rt, top), isFilled: !stroked, isClosed: true);
            c.LineTo(new Point(right - rt, top), stroked, false);
            if (rt > 0) c.ArcTo(new Point(right, top + rt), new Size(rt, rt), 0, false, SweepDirection.Clockwise, stroked, false);
            c.LineTo(new Point(right, bottom - rb), stroked, false);
            if (rb > 0) c.ArcTo(new Point(right - rb, bottom), new Size(rb, rb), 0, false, SweepDirection.Clockwise, stroked, false);
            c.LineTo(new Point(left + rb, bottom), stroked, false);
            if (rb > 0) c.ArcTo(new Point(left, bottom - rb), new Size(rb, rb), 0, false, SweepDirection.Clockwise, stroked, false);
            c.LineTo(new Point(left, top + rt), stroked, false);
            if (rt > 0) c.ArcTo(new Point(left + rt, top), new Size(rt, rt), 0, false, SweepDirection.Clockwise, stroked, false);
        }
        path.Freeze();
        return path;
    }

    /// <summary>The outline's centerline: closed all round, or down the left side, round the bottom and up the right (the top is the display's edge).</summary>
    static StreamGeometry Outline(double left, double top, double right, double bottom, double rt, double rb, bool closed)
    {
        if (closed) return Shape(left, top, right, bottom, rt, rb, stroked: true);
        rb = Math.Min(rb, Math.Min((right - left) / 2, Math.Max(0, bottom - top)));
        var path = new StreamGeometry();
        using (var c = path.Open())
        {
            c.BeginFigure(new Point(left, top), isFilled: false, isClosed: false);
            c.LineTo(new Point(left, bottom - rb), true, false);
            if (rb > 0) c.ArcTo(new Point(left + rb, bottom), new Size(rb, rb), 0, false, SweepDirection.Counterclockwise, true, false);
            c.LineTo(new Point(right - rb, bottom), true, false);
            if (rb > 0) c.ArcTo(new Point(right, bottom - rb), new Size(rb, rb), 0, false, SweepDirection.Counterclockwise, true, false);
            c.LineTo(new Point(right, top), true, false);
        }
        path.Freeze();
        return path;
    }

    static byte Byte(double alpha) => (byte)Math.Round(255 * Math.Clamp(alpha, 0, 1), MidpointRounding.AwayFromZero);

    static Color Lerp(Color a, Color b, double t)
    {
        byte M(byte x, byte y) => (byte)Math.Round(x + (y - x) * t, MidpointRounding.AwayFromZero);
        return Color.FromRgb(M(a.R, b.R), M(a.G, b.G), M(a.B, b.B));
    }
}
