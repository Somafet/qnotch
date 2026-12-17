using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.Windows.Shapes.Path;
using QNotch.Theme;

namespace QNotch.Shell.Onboarding;

/// <summary>
/// The hero of the tour's tabs step (spec/onboarding.md, Motion, `tabs`): the top of a maximized browser with the pill hanging over its tab
/// strip. A loop shows tabs opening under the pill, the pill gliding aside, then tucking into a line that a click goes through, then the tabs
/// closing again. With Shrink to a thin line on, the pill is the line for the whole round. It runs only while <see cref="Start"/>ed and full motion is on; otherwise it shows one settled frame. Opacity and render
/// transforms only, all in browser coordinates (DIPs from the strip's left edge).
/// </summary>
internal sealed class TourTabs
{
    // Narrower than the tour so its own close button never sits next to the browser's.
    const double BrowserW = 600, BrowserH = 168, StripH = 38, TabW = 72, TabStep = 76, TabLeft = 8, TabTop = 7, PlusW = 28;
    const double PillW = 120, PillH = 38, TuckH = 5, ButtonsW = 108;
    const double Own = BrowserW / 2;
    // Four tabs and the + end at 340; the empty strip runs to the window buttons at 492. The pill keeps 8 DIPs from both, as the real one
    // does. Six tabs and the + reach the buttons: no room left, so the pill tucks.
    const double Aside = TabLeft + 3 * TabStep + TabW + 4 + PlusW + 8 + PillW / 2;
    const int Tabs = 6, Base = 2;

    readonly Func<bool> _anim, _on, _thin;
    readonly Canvas _stage;
    readonly List<Grid> _tabs = [];
    readonly List<Border> _selected = [];
    readonly Grid _plus;
    readonly Border _pill;
    readonly UIElement _segments;
    readonly Path _pointer;
    readonly DispatcherTimer _timer = new(DispatcherPriority.Background);
    List<(int Ms, Action Do)> _plan = [];
    int _next;

    public FrameworkElement Hero { get; }

    /// <param name="anim">Full motion right now (the loop stops when it turns false).</param>
    /// <param name="on">The tour's Make room for tabs switch.</param>
    /// <param name="thin">Its Shrink to a thin line switch.</param>
    public TourTabs(Func<bool> anim, Func<bool> on, Func<bool> thin)
    {
        _anim = anim; _on = on; _thin = thin;
        _stage = new Canvas { Width = BrowserW, Height = BrowserH, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, ClipToBounds = true };
        _stage.Children.Add(Browser());

        for (var i = 0; i < Tabs; i++)
        {
            var tab = Tab(i, out var selected);
            Canvas.SetLeft(tab, TabLeft + i * TabStep);
            Canvas.SetTop(tab, TabTop);
            _tabs.Add(tab);
            _selected.Add(selected);
            _stage.Children.Add(tab);
        }

        _plus = new Grid { Width = PlusW, Height = PlusW };
        _plus.Children.Add(Centered(TourArt.Glyph("", 11, "TextSecondaryBrush")));
        Canvas.SetLeft(_plus, PlusAt(Base));
        Canvas.SetTop(_plus, (StripH - PlusW) / 2 + 2);
        _stage.Children.Add(_plus);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Height = StripH };
        foreach (var g in new[] { "", "", "" })
            buttons.Children.Add(new Grid { Width = ButtonsW / 3, Height = StripH, Children = { Centered(TourArt.Glyph(g, 9.5, "TextSecondaryBrush")) } });
        Canvas.SetLeft(buttons, BrowserW - ButtonsW);
        _stage.Children.Add(buttons);

        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var music = TourArt.Glyph(Glyphs.Music, 12.5, "AccentBrush");
        music.Margin = new Thickness(0, 0, 8, 0);
        row.Children.Add(music);
        row.Children.Add(TourArt.Text("09:41", 12.5, weight: FontWeights.SemiBold));
        _segments = row;
        _pill = TourArt.Pill(row, PillW);
        _pill.Width = PillW;
        _pill.Padding = new Thickness(0, 0, 0, 1);
        Canvas.SetLeft(_pill, Own - PillW / 2);
        _stage.Children.Add(_pill);

        _pointer = TourArt.Pointer();
        Canvas.SetLeft(_pointer, TabLeft + 3 * TabStep + TabW / 2 - 2);
        Canvas.SetTop(_pointer, 19);
        _stage.Children.Add(_pointer);

        Hero = _stage;
        _timer.Tick += (_, _) => Tick();
        Settled();
    }

    static FrameworkElement Centered(FrameworkElement e)
    {
        e.HorizontalAlignment = HorizontalAlignment.Center;
        e.VerticalAlignment = VerticalAlignment.Center;
        return e;
    }

    static double PlusAt(int tabs) => TabLeft + tabs * TabStep;

    /// <summary>The window behind the strip: strip color on top, then the toolbar with an address bar, then a page fading out downward.</summary>
    static Border Browser()
    {
        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(StripH) });
        g.RowDefinitions.Add(new RowDefinition());
        var page = new StackPanel();
        page.SetResourceReference(Panel.BackgroundProperty, "CardBrush");
        var bar = new Grid { Height = 34 };
        var nav = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        foreach (var glyph in new[] { "", "", "" })
        {
            var t = TourArt.Glyph(glyph, 10, "TextTertiaryBrush");
            t.Margin = new Thickness(0, 0, 12, 0);
            nav.Children.Add(t);
        }
        bar.Children.Add(nav);
        var address = new Border { Height = 22, CornerRadius = new CornerRadius(11), Margin = new Thickness(96, 0, 40, 0), VerticalAlignment = VerticalAlignment.Center };
        address.SetResourceReference(Border.BackgroundProperty, "ControlBrush");
        address.Child = new Border { Width = 130, Height = 5, CornerRadius = new CornerRadius(2.5), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(14, 0, 0, 0), Opacity = 0.7 };
        ((Border)address.Child).SetResourceReference(Border.BackgroundProperty, "StrokeStrongBrush");
        bar.Children.Add(address);
        page.Children.Add(bar);
        var rule = new Border { Height = 1 };
        rule.SetResourceReference(Border.BackgroundProperty, "StrokeBrush");
        page.Children.Add(rule);
        // A page as skeleton lines: no words, so nothing to translate.
        foreach (var (w, top) in new[] { (260.0, 18.0), (400.0, 12.0), (340.0, 8.0), (370.0, 8.0) })
        {
            var line = new Border { Width = w, Height = top == 18 ? 9 : 6, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(90, top, 0, 0) };
            line.SetResourceReference(Border.BackgroundProperty, "ControlHoverBrush");
            page.Children.Add(line);
        }
        Grid.SetRow(page, 1);
        g.Children.Add(page);

        var fade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1), GradientStops = { new(Colors.Black, 0), new(Colors.Black, 0.5), new(Color.FromArgb(0, 0, 0, 0), 1) } };
        fade.Freeze();
        var frame = new Border { Width = BrowserW, Height = BrowserH, BorderThickness = new Thickness(1, 0, 1, 1), CornerRadius = new CornerRadius(0, 0, 14, 14), Child = g, ClipToBounds = true, OpacityMask = fade };
        frame.SetResourceReference(Border.BackgroundProperty, "ControlBrush");
        frame.SetResourceReference(Border.BorderBrushProperty, "StrokeBrush");
        return frame;
    }

    /// <summary>One tab: a favicon and a title as a skeleton line. <paramref name="selected"/> is the page-colored back that marks the selected tab.</summary>
    static Grid Tab(int i, out Border selected)
    {
        var g = new Grid { Width = TabW, Height = StripH - TabTop };
        selected = new Border { CornerRadius = new CornerRadius(8, 8, 0, 0), Opacity = 0 };
        selected.SetResourceReference(Border.BackgroundProperty, "CardBrush");
        g.Children.Add(selected);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(11, 0, 0, 1), VerticalAlignment = VerticalAlignment.Center };
        var icon = new Ellipse { Width = 10, Height = 10, Margin = new Thickness(0, 0, 8, 0) };
        icon.SetResourceReference(Shape.FillProperty, (i % 4) switch { 0 => "AccentBrush", 1 => "WarningBrush", 2 => "SuccessBrush", _ => "DangerBrush" });
        row.Children.Add(icon);
        var title = new Border { Width = 28 + i % 3 * 5, Height = 5, CornerRadius = new CornerRadius(2.5), VerticalAlignment = VerticalAlignment.Center, Opacity = 0.8 };
        title.SetResourceReference(Border.BackgroundProperty, "StrokeStrongBrush");
        row.Children.Add(title);
        g.Children.Add(row);
        return g;
    }

    // ---------- states ----------

    /// <summary>Drops every running tween and shows <paramref name="tabs"/> tabs, the first selected, the pill at <paramref name="x"/>.</summary>
    void Snap(int tabs, double x, bool tucked)
    {
        for (var i = 0; i < Tabs; i++)
        {
            TourMotion.Clear(_tabs[i]);
            _tabs[i].Opacity = i < tabs ? 1 : 0;
            TourMotion.Xf(_tabs[i]).Move.X = 0;
            TourMotion.Clear(_selected[i]);
            _selected[i].Opacity = i == 0 ? 1 : 0;
        }
        TourMotion.Clear(_plus);
        TourMotion.Xf(_plus).Move.X = PlusAt(tabs) - PlusAt(Base);
        TourMotion.Clear(_pill);
        var (scale, move) = TourMotion.Xf(_pill, new Point(0.5, 0));
        move.X = x - Own;
        scale.ScaleY = tucked ? TuckH / PillH : 1;
        TourMotion.Clear(_segments);
        _segments.Opacity = tucked ? 0 : 1;
        TourMotion.Clear(_pointer);
        _pointer.Opacity = 0;
    }

    /// <summary>The one frame without motion: four tabs, the pill aside (Make room for tabs on), over them (off) or the thin line.</summary>
    void Settled() => Snap(4, _on() && !_thin() ? Aside : Own, _thin());

    void Open(int i)
    {
        TourMotion.Run(_tabs[i], UIElement.OpacityProperty, 0, 1, 200, 0, TourMotion.Out);
        TourMotion.Run(TourMotion.Xf(_tabs[i]).Move, TranslateTransform.XProperty, -10, 0, 220, 0, TourMotion.Out);
        PlusTo(i + 1, 0);
    }

    void PlusTo(int tabs, double delay)
    {
        var move = TourMotion.Xf(_plus).Move;
        TourMotion.Run(move, TranslateTransform.XProperty, move.X, PlusAt(tabs) - PlusAt(Base), 220, delay, TourMotion.Out);
    }

    /// <summary>Tabs past <paramref name="tabs"/> close, the last first, and the first tab is selected again.</summary>
    void CloseTo(int tabs)
    {
        Select(0);
        var d = 0.0;
        for (var i = Tabs - 1; i >= tabs; i--, d += 60)
            if (_tabs[i].Opacity > 0) TourMotion.Run(_tabs[i], UIElement.OpacityProperty, 1, 0, 160, d, TourMotion.In);
        PlusTo(tabs, 60);
    }

    void Select(int index)
    {
        for (var i = 0; i < Tabs; i++)
        {
            var to = i == index ? 1.0 : 0.0;
            if (Math.Abs(_selected[i].Opacity - to) > 0.01) TourMotion.Run(_selected[i], UIElement.OpacityProperty, _selected[i].Opacity, to, 150, 0, TourMotion.Out);
        }
    }

    /// <summary>The pill glides to <paramref name="x"/> (strong ease-in-out) and tucks or untucks (180 ms; the segments fade first or last).</summary>
    void PillTo(double x, bool tuck)
    {
        var (scale, move) = TourMotion.Xf(_pill, new Point(0.5, 0));
        if (Math.Abs(move.X - (x - Own)) > 0.5) TourMotion.Run(move, TranslateTransform.XProperty, move.X, x - Own, 420, 0, TourMotion.InOut);
        var height = tuck ? TuckH / PillH : 1;
        if (Math.Abs(scale.ScaleY - height) < 0.01) return;
        TourMotion.Run(scale, ScaleTransform.ScaleYProperty, scale.ScaleY, height, 180, tuck ? 60 : 0, TourMotion.Out);
        TourMotion.Run(_segments, UIElement.OpacityProperty, _segments.Opacity, tuck ? 0 : 1, tuck ? 90 : 140, tuck ? 0 : 120, TourMotion.Out);
    }

    void PointIn() => TourMotion.Enter(_pointer, 90, 80, 560, 0, TourMotion.OutQuint);

    void Click()
    {
        TourMotion.Press(_pointer, 0, depth: 0.88);
        Select(3);
    }

    void PointOut() => TourMotion.Run(_pointer, UIElement.OpacityProperty, 1, 0, 200, 0, TourMotion.Out);

    // ---------- the loop ----------

    /// <summary>One round, in ms from its start. The last entry ends it; the next round starts from two tabs again.</summary>
    List<(int, Action)> Round() => _thin()
        ? [
            (900, () => Open(2)), (1150, () => Open(3)), (2000, PointIn), (2650, Click), (3700, PointOut),
            (4300, () => Open(4)), (4550, () => Open(5)), (6300, () => CloseTo(Base)), (7900, () => { }),
        ]
        : _on()
        ? [
            (900, () => Open(2)), (1150, () => Open(3)), (1600, () => PillTo(Aside, false)),
            (3000, () => Open(4)), (3250, () => Open(5)), (3700, () => PillTo(Own, true)),
            (4600, PointIn), (5250, Click), (6300, PointOut),
            (6900, () => CloseTo(Base)), (7500, () => PillTo(Own, false)),
            (9000, () => { }),
        ]
        : [
            (900, () => Open(2)), (1150, () => Open(3)), (2900, () => Open(4)), (3150, () => Open(5)),
            (5400, () => CloseTo(Base)), (7000, () => { }),
        ];

    /// <summary>Starts the loop from two tabs (full motion), or shows the settled frame.</summary>
    public void Start()
    {
        Stop();
        if (!_anim()) { Settled(); return; }
        Snap(Base, Own, _thin());
        _plan = Round();
        _next = 0;
        Schedule(_plan[0].Ms);
    }

    public void Stop() => _timer.Stop();

    /// <summary>The switch changed: the round starts over with a short fade (a cut without motion).</summary>
    public void Changed()
    {
        Start();
        if (_anim()) TourMotion.Run(_stage, UIElement.OpacityProperty, 0, 1, 160, 0, TourMotion.Out);
    }

    void Schedule(int ms)
    {
        _timer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, ms));
        _timer.Start();
    }

    void Tick()
    {
        _timer.Stop();
        if (!_anim()) { Settled(); return; }
        var (at, step) = _plan[_next];
        step();
        if (++_next >= _plan.Count) { _plan = Round(); _next = 0; Schedule(_plan[0].Ms); return; }
        Schedule(_plan[_next].Ms - at);
    }
}
