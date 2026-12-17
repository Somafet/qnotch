using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using QNotch.Theme;

namespace QNotch.Shell.Onboarding;

/// <summary>
/// The picture on a card of the quit question's fixes step (spec/analytics.md, Fixes): the top of a screen with browser tabs and the pill, and
/// what the fix does to them. Every element's own values are the still picture; <see cref="Start"/> runs one endless loop over them and
/// <see cref="Stop"/> drops it. Opacity and render transforms only. All coordinates are DIPs from the picture's top left.
/// </summary>
internal sealed class QuitFixArt
{
    const double H = 118, StripH = 26, TabW = 38, TabStep = 41, TabTop = 5, PillW = 62, PillH = 21, LineH = 5, PanelH = 78;

    /// <summary>A step of a loop: from <paramref name="At"/> ms, over <paramref name="Ms"/>, to <paramref name="To"/>.</summary>
    readonly record struct Step(double At, double Ms, double To, IEasingFunction? Ease = null);

    readonly Canvas _stage;
    readonly double _w, _mid, _loop;
    readonly int _before;
    readonly List<(IAnimatable Target, DependencyProperty Property, AnimationTimeline Loop)> _tracks = [];

    public FrameworkElement View => _stage;
    public bool Running { get; private set; }

    /// <param name="fix">A <see cref="Core.QuitQuestion.Fixes"/> id.</param>
    /// <param name="width">The card's inner width.</param>
    /// <param name="radius">The card's inner corner radius, which clips the picture's top corners.</param>
    public QuitFixArt(string fix, double width, double radius)
    {
        (_w, _mid) = (width, Math.Round(width / 2));
        _loop = fix == "open_on_click" ? 7200 : 6000;
        // One tab sits exactly under the pill, with as many before it as fit.
        _before = (int)Math.Floor((_mid - TabW / 2 - 4) / TabStep);
        _stage = new Canvas { Width = width, Height = H, IsHitTestVisible = false, Clip = new RectangleGeometry(new Rect(0, 0, width, H + radius), radius, radius) };
        _stage.Children.Add(Screen());
        switch (fix)
        {
            case "thin_line": ThinLine(); break;
            case "make_room_for_tabs": MakeRoom(); break;
            default: OpenOnClick(); break;
        }
    }

    public void Start()
    {
        if (Running) return;
        Running = true;
        foreach (var (target, property, loop) in _tracks) target.BeginAnimation(property, loop);
    }

    public void Stop()
    {
        if (!Running) return;
        Running = false;
        foreach (var (target, property, _) in _tracks) target.BeginAnimation(property, null);
    }

    // ---------- the three loops ----------

    void ThinLine()
    {
        var first = Tab(0);
        for (var i = 1; i < _before; i++) Tab(i);
        var under = Tab(_before);
        Plus(_before + 1);
        var (pill, segments) = Pill();
        var (scale, _) = TourMotion.Xf(pill, new Point(0.5, 0));
        Play(segments, UIElement.OpacityProperty, 0, 1, new(1100, 90, 0), new(5300, 140, 1));
        Play(scale, ScaleTransform.ScaleYProperty, LineH / PillH, 1, new(1160, 180, LineH / PillH, TourMotion.Out), new(5180, 180, 1, TourMotion.Out));
        ClickTab(first, under, 1900);
    }

    void MakeRoom()
    {
        var first = Tab(0);
        for (var i = 1; i < _before; i++) Tab(i);
        var under = Tab(_before);
        var plus = Plus(_before + 1);
        var (pill, _) = Pill();
        var aside = TabLeft(_before + 1) + 15 + 5 + PillW / 2 - _mid;
        Play(under.Root, UIElement.OpacityProperty, 1, 0, new(800, 200, 1, TourMotion.Out), new(4900, 160, 0));
        Play(TourMotion.Xf(under.Root).Move, TranslateTransform.XProperty, 0, -8, new(800, 220, 0, TourMotion.Out), new(5400, 0, -8));
        Play(TourMotion.Xf(plus).Move, TranslateTransform.XProperty, 0, -TabStep, new(800, 220, 0, TourMotion.Out), new(4960, 220, -TabStep, TourMotion.Out));
        Play(TourMotion.Xf(pill, new Point(0.5, 0)).Move, TranslateTransform.XProperty, aside, 0, new(1100, 420, aside, TourMotion.InOut), new(5200, 420, 0, TourMotion.InOut));
        ClickTab(first, under, 1900);
    }

    void OpenOnClick()
    {
        Tab(0);
        for (var i = 1; i <= _before; i++) Tab(i);
        Plus(_before + 1);
        Pill();
        var panel = Panel();
        Play(panel, UIElement.OpacityProperty, 1, 0, new(3350, 120, 1, TourMotion.Out), new(5700, 160, 0));
        Play(TourMotion.Xf(panel, new Point(0.5, 0)).Scale, ScaleTransform.ScaleYProperty, 1, PillH / PanelH, new(3350, 240, 1, TourMotion.Out), new(5700, 180, PillH / PanelH, TourMotion.Out));

        var (pointer, arrow, ring) = Pointer();
        var move = TourMotion.Xf(pointer).Move;
        double startX = _w - 34, startY = 78, restX = _mid - 66, restY = 66, pillX = _mid + 4, pillY = 11, outX = _w - 14, outY = 92;
        Play(pointer, UIElement.OpacityProperty, 1, 0, new(400, 200, 1), new(6100, 200, 0));
        // Onto the pill, off it again without anything opening, back for the click, then outside.
        Play(move, TranslateTransform.XProperty, pillX, startX, new(400, 560, pillX, TourMotion.Out), new(1700, 420, restX, TourMotion.InOut), new(2600, 420, pillX, TourMotion.InOut), new(4800, 460, outX, TourMotion.InOut), new(6400, 0, startX));
        Play(move, TranslateTransform.YProperty, pillY, startY, new(400, 560, pillY, TourMotion.Out), new(1700, 420, restY, TourMotion.InOut), new(2600, 420, pillY, TourMotion.InOut), new(4800, 460, outY, TourMotion.InOut), new(6400, 0, startY));
        Click(arrow, ring, 3250, 5600);
    }

    /// <summary>The pointer comes in, clicks the tab that was under the pill, and leaves; the first tab is selected again before the next round.</summary>
    void ClickTab((Grid Root, Border Selected) first, (Grid Root, Border Selected) under, double at)
    {
        var (pointer, arrow, ring) = Pointer();
        var move = TourMotion.Xf(pointer).Move;
        double x = _mid + 2, y = 16;
        Play(pointer, UIElement.OpacityProperty, 1, 0, new(at, 240, 1), new(4300, 200, 0));
        Play(move, TranslateTransform.XProperty, x, x + 54, new(at, 560, x, TourMotion.OutQuint), new(4600, 0, x + 54));
        Play(move, TranslateTransform.YProperty, y, y + 58, new(at, 560, y, TourMotion.OutQuint), new(4600, 0, y + 58));
        Click(arrow, ring, at + 750);
        Play(under.Selected, UIElement.OpacityProperty, 1, 0, new(at + 830, 120, 1), new(4800, 150, 0));
        Play(first.Selected, UIElement.OpacityProperty, 0, 1, new(at + 830, 120, 0), new(4800, 150, 1));
    }

    void Click(UIElement arrow, UIElement ring, params double[] at)
    {
        var press = TourMotion.Xf(arrow, new Point(0, 0)).Scale;
        var grow = TourMotion.Xf(ring).Scale;
        var down = at.SelectMany(t => new Step[] { new(t, 90, 0.82, TourMotion.Out), new(t + 90, 170, 1, TourMotion.Out) }).ToArray();
        var wide = at.SelectMany(t => new Step[] { new(t + 60, 360, 1, TourMotion.Out), new(t + 500, 0, 0.3) }).ToArray();
        Play(press, ScaleTransform.ScaleXProperty, 1, 1, down);
        Play(press, ScaleTransform.ScaleYProperty, 1, 1, down);
        Play(grow, ScaleTransform.ScaleXProperty, 1, 0.3, wide);
        Play(grow, ScaleTransform.ScaleYProperty, 1, 0.3, wide);
        Play(ring, UIElement.OpacityProperty, 0.6, 0, at.SelectMany(t => new Step[] { new(t + 60, 40, 0.9), new(t + 100, 320, 0) }).ToArray());
    }

    /// <summary>Gives <paramref name="p"/> its still value and a track of the loop, which starts at <paramref name="start"/> and must end there too.</summary>
    void Play(IAnimatable target, DependencyProperty p, double still, double start, params Step[] steps)
    {
        ((DependencyObject)target).SetValue(p, still);
        static KeyTime Time(double ms) => KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms));
        var a = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(_loop), RepeatBehavior = RepeatBehavior.Forever };
        a.KeyFrames.Add(new DiscreteDoubleKeyFrame(start, Time(0)));
        var value = start;
        foreach (var s in steps)
        {
            a.KeyFrames.Add(new DiscreteDoubleKeyFrame(value, Time(s.At)));
            a.KeyFrames.Add(s.Ms > 0 ? new EasingDoubleKeyFrame(s.To, Time(s.At + s.Ms), s.Ease) : new DiscreteDoubleKeyFrame(s.To, Time(s.At)));
            value = s.To;
        }
        Timeline.SetDesiredFrameRate(a, 60); // endless, so a fast display does not redraw three small pictures at its full rate
        a.Freeze();
        _tracks.Add((target, p, a));
    }

    // ---------- the parts ----------

    double TabLeft(int i) => _mid - TabW / 2 + (i - _before) * TabStep;

    T At<T>(T el, double x, double y) where T : UIElement
    {
        Canvas.SetLeft(el, x);
        Canvas.SetTop(el, y);
        _stage.Children.Add(el);
        return el;
    }

    static Border Block(double w, double h, string brush, double radius = -1) =>
        TourArt.Brush(new Border { Width = w, Height = h, CornerRadius = new CornerRadius(radius < 0 ? h / 2 : radius) }, Border.BackgroundProperty, brush);

    /// <summary>The tour's backdrop with a maximized window on it: the tab strip, then a page of skeleton lines.</summary>
    Grid Screen()
    {
        var g = TourArt.Backdrop(H);
        g.Width = _w;
        var strip = Block(_w, StripH, "ControlPressedBrush", 0);
        strip.VerticalAlignment = VerticalAlignment.Top;
        g.Children.Add(strip);
        var page = TourArt.Brush(new StackPanel { Margin = new Thickness(0, StripH, 0, 1) }, System.Windows.Controls.Panel.BackgroundProperty, "CardBrush");
        foreach (var (share, top) in new[] { (0.34, 16.0), (0.66, 10.0), (0.58, 7.0), (0.62, 7.0) })
        {
            var line = Block(Math.Round(_w * share), top == 16 ? 6 : 4, "ControlHoverBrush");
            line.HorizontalAlignment = HorizontalAlignment.Left;
            line.Margin = new Thickness(Math.Round(_w * 0.14), top, 0, 0);
            page.Children.Add(line);
        }
        g.Children.Add(page);
        return g;
    }

    (Grid Root, Border Selected) Tab(int i)
    {
        var selected = TourArt.Brush(new Border { CornerRadius = new CornerRadius(6, 6, 0, 0), Opacity = i == 0 ? 1 : 0 }, Border.BackgroundProperty, "CardBrush");
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(TourArt.Brush(new Ellipse { Width = 6, Height = 6, Margin = new Thickness(0, 0, 4, 0) }, Shape.FillProperty,
            (i % 4) switch { 0 => "AccentBrush", 1 => "WarningBrush", 2 => "SuccessBrush", _ => "DangerBrush" }));
        row.Children.Add(Block(13, 3, "StrokeStrongBrush"));
        return (At(new Grid { Width = TabW, Height = StripH - TabTop, Children = { selected, row } }, TabLeft(i), TabTop), selected);
    }

    Grid Plus(int tabs)
    {
        var glyph = TourArt.Glyph("\uE710", 7.5, "TextSecondaryBrush");
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        return At(new Grid { Width = 15, Height = StripH - TabTop, Children = { glyph } }, TabLeft(tabs) - 2, TabTop);
    }

    (Border Pill, UIElement Segments) Pill()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var music = TourArt.Glyph(Glyphs.Music, 8, "AccentBrush");
        music.Margin = new Thickness(0, 0, 5, 0);
        row.Children.Add(music);
        row.Children.Add(TourArt.Text("09:41", 8.5, weight: FontWeights.SemiBold));
        return (At(Surface(PillW, PillH, 9, row), _mid - PillW / 2, 0), row);
    }

    /// <summary>The open panel: the surface with a few cards.</summary>
    Border Panel()
    {
        var w = Math.Min(Math.Round(_w * 0.8), 200);
        const double gap = 6, top = 20;
        double inner = w - 2 - 2 * gap, left = Math.Round(inner * 0.45), right = inner - left - gap, h = PanelH - 1 - top - gap, half = (h - gap) / 2;
        var c = new Canvas();
        void Card(double x, double y, double cw, double ch, string mark)
        {
            var card = Block(cw, ch, "ControlHoverBrush", 5);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(TourArt.Brush(new Ellipse { Width = 6, Height = 6, Margin = new Thickness(0, 0, 5, 0) }, Shape.FillProperty, mark));
            row.Children.Add(Block(Math.Round(cw * 0.45), 3, "StrokeStrongBrush"));
            card.Child = row;
            Canvas.SetLeft(card, x);
            Canvas.SetTop(card, y);
            c.Children.Add(card);
        }
        Card(gap, top, left, h, "AccentBrush");
        Card(gap + left + gap, top, right, half, "SuccessBrush");
        Card(gap + left + gap, top + half + gap, right, half, "WarningBrush");
        return At(Surface(w, PanelH, 11, c), Math.Round(_mid - w / 2), 0);
    }

    static Border Surface(double w, double h, double radius, UIElement child)
    {
        var b = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(0, 0, radius, radius), BorderThickness = new Thickness(1, 0, 1, 1), Child = child };
        return TourArt.Brush(TourArt.Brush(b, Border.BackgroundProperty, "SurfaceBrush"), Border.BorderBrushProperty, "StrokeStrongBrush");
    }

    /// <summary>The pointer with its tip at the origin of <c>Root</c>, which moves, and the ring a click sends out around the tip.</summary>
    (Canvas Root, UIElement Arrow, UIElement Ring) Pointer()
    {
        const double r = 11;
        var ring = TourArt.Brush(new Ellipse { Width = 2 * r, Height = 2 * r, StrokeThickness = 1.5 }, Shape.StrokeProperty, "AccentBrush");
        Canvas.SetLeft(ring, -r);
        Canvas.SetTop(ring, -r);
        var arrow = TourArt.Pointer();
        arrow.LayoutTransform = new ScaleTransform(0.78, 0.78);
        return (At(new Canvas { Children = { ring, arrow } }, 0, 0), arrow, ring);
    }
}
