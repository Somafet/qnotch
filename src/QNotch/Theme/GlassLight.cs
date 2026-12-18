using System.Windows;
using System.Windows.Media;
using QNotch.Core;

namespace QNotch.Theme;

/// <summary>
/// The light inside a glass panel's rim (spec/themes.md, Glass): the 6-wide glow inside the outline and the pointer light on the rim. It sits over the
/// <see cref="GlassSheen"/> in the notch's surface, fills the area inside the outline and draws the outline's own pixels just outside itself (the surface clips).
/// It follows the style's <see cref="ThemeManager.GlassKey"/>, so it draws nothing with Default, a flat style or increased contrast.
/// <para>Drawn once per change of style, size or corner radius. A pointer move only moves the light's center, at most once per frame;
/// nothing runs while the pointer rests or is away.</para>
/// </summary>
public sealed class GlassLight : FrameworkElement
{
    /// <summary>Width of the glow inside the outline, in DIPs.</summary>
    public const int GlowWidth = 6;
    /// <summary>Distance at which the pointer light is gone, in DIPs.</summary>
    public const double Reach = 96;

    public static readonly DependencyProperty FinishProperty = DependencyProperty.Register(nameof(Finish), typeof(GlassFinish), typeof(GlassLight),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GlassLight)d).Point(null)));

    /// <summary>The bottom corners' radius of the surface's outer edge.</summary>
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(nameof(Radius), typeof(double), typeof(GlassLight),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    readonly RadialGradientBrush _light = new() { MappingMode = BrushMappingMode.Absolute, RadiusX = Reach, RadiusY = Reach, Opacity = 0 };
    Point? _pending;
    bool _hooked;

    public GlassLight()
    {
        IsHitTestVisible = false;
        Focusable = false;
        SetResourceReference(FinishProperty, ThemeManager.GlassKey);
        Motion.Changed += () => { if (!Motion.Enabled) Point(null); }; // reduced motion: no pointer light
    }

    public GlassFinish? Finish { get => (GlassFinish?)GetValue(FinishProperty); set => SetValue(FinishProperty, value); }
    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }

    /// <summary>The pointer light shows now (for checks).</summary>
    internal bool Lit => _light.Opacity > 0;
    /// <summary>Where the pointer light is centered, in this element's coordinates (for checks).</summary>
    internal Point LightCenter => _light.Center;

    /// <summary>The pointer is at <paramref name="at"/> (this element's coordinates) over the open panel, or left it (null): the light goes at once.</summary>
    public void Point(Point? at)
    {
        if (at is null || Finish is null || !Motion.Enabled)
        {
            _pending = null;
            _light.Opacity = 0;
            Unhook();
            return;
        }
        _pending = at;
        if (_hooked) return;
        _hooked = true;
        CompositionTarget.Rendering += OnFrame;
    }

    void OnFrame(object? sender, EventArgs e)
    {
        Unhook();
        if (_pending is not { } at) return;
        _pending = null;
        _light.Center = _light.GradientOrigin = at;
        _light.Opacity = 1;
    }

    void Unhook()
    {
        if (!_hooked) return;
        _hooked = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Finish is not { } g || ActualWidth <= 0 || ActualHeight <= 0) return;
        double w = ActualWidth, h = ActualHeight, r = Math.Max(0, Radius - 0.5);

        // The rim's colors over the surface's whole height: the outline adds one row below this element.
        var rim = new LinearGradientBrush(g.RimStart, g.RimEnd, new Point(0, 0), new Point(0, h + 1)) { MappingMode = BrushMappingMode.Absolute };
        rim.Freeze();
        var pen = new Pen(rim, 1);
        pen.Freeze();
        var glow = 0.25 * g.Sheen / 100;
        if (glow > 0)
            for (var i = 1; i <= GlowWidth; i++)
            {
                // From the rim's color at the outline to nothing, one ring per DIP.
                dc.PushOpacity(glow * (1 - (i - 0.5) / GlowWidth));
                dc.DrawGeometry(null, pen, Outline(-0.5 + i, w + 0.5 - i, h + 0.5 - i, Math.Max(0, r - i)));
                dc.Pop();
            }

        // The pointer light: the rim's own pixels mixed toward white by 0.5 × sheen / 100 × (1 - d / 96).
        var peak = 0.5 * g.Sheen / 100;
        _light.GradientStops = [new(Color.FromArgb((byte)Math.Round(255 * peak), 255, 255, 255), 0), new(Color.FromArgb(0, 255, 255, 255), 1)];
        var light = new Pen(_light, 1);
        dc.DrawGeometry(null, light, Outline(-0.5, w + 0.5, h + 0.5, r));
    }

    /// <summary>The outline's centerline down the left side, round the bottom corners and up the right side; the top is the display's edge.</summary>
    static StreamGeometry Outline(double left, double right, double bottom, double radius)
    {
        radius = Math.Min(radius, Math.Min((right - left) / 2, Math.Max(0, bottom)));
        var path = new StreamGeometry();
        using (var c = path.Open())
        {
            c.BeginFigure(new Point(left, 0), isFilled: false, isClosed: false);
            c.LineTo(new Point(left, bottom - radius), true, false);
            if (radius > 0) c.ArcTo(new Point(left + radius, bottom), new Size(radius, radius), 0, false, SweepDirection.Counterclockwise, true, false);
            c.LineTo(new Point(right - radius, bottom), true, false);
            if (radius > 0) c.ArcTo(new Point(right, bottom - radius), new Size(radius, radius), 0, false, SweepDirection.Counterclockwise, true, false);
            c.LineTo(new Point(right, 0), true, false);
        }
        path.Freeze();
        return path;
    }
}
