using System.Windows;
using System.Windows.Media;
using QNotch.Core;

namespace QNotch.Theme;

/// <summary>One reading behind the notch content. All colors interpolate between the theme's two contrast-checked endpoints.</summary>
/// <param name="Bubbles">The processor's quarter as the stats module gives it: 1 below 25%, up to 4 from 75%.</param>
internal readonly record struct LevelFill(ThemeLevel Colors, double Fraction, int Bubbles)
{
    // Calm bubbles that take turns. Each slot rises once per period, then rests, and the next rise starts in another lane.
    internal static readonly double[] Periods = [15, 19, 17, 21];
    internal static readonly double[] PanelRadii = [4.0, 3.0, 3.6, 2.6], PillRadii = [2.4, 1.8];
    internal static readonly double[] Lanes = [0.16, 0.64, 0.32, 0.80, 0.48];
    internal const double SlotShift = 0.04;
    /// <summary>Where each slot's bubble rests in still water, as a share of the depth from the bottom.</summary>
    internal static readonly double[] StillHeights = [0.25, 0.55, 0.40, 0.70];
    internal const double PanelSpeed = 16, PillSpeed = 6, MinRest = 3;
    const double Wobble = 1.5, PillWobble = 0.8, WobbleHz = 0.5, Offset = 0.37, Below = 2, FadeOut = 4;

    /// <summary>How many bubbles take turns: one for each quarter of the processor reached, at most two on the pill.</summary>
    public int Count(bool pill) => Math.Clamp(Bubbles, 1, pill ? PillRadii.Length : PanelRadii.Length);

    /// <summary>The lane of a slot's <paramref name="rise"/>th period, as a fraction of the width. The shift keeps two slots rising at once out of one column.</summary>
    internal static double Lane(int slot, long rise) => Lanes[(int)((rise + 2 * slot) % Lanes.Length)] + SlotShift * slot;

    /// <summary>Each rising bubble's centre, radius and opacity; resting slots give none. <paramref name="time"/> in seconds; null: still water.</summary>
    internal IEnumerable<(double X, double Y, double R, double Alpha)> BubblesAt(double w, double h, SurfaceWave wave, double? time, bool pill)
    {
        double depth = Fraction * h, top = h - depth, clearance = Math.Min(depth, top);
        for (var i = 0; i < Count(pill); i++)
        {
            var r = pill ? PillRadii[i] : PanelRadii[i];
            var cycle = time is { } now ? Math.Max(0, now) / Periods[i] + i * Offset : 0;
            var rise = (long)Math.Floor(cycle);
            var lane = Lane(i, rise);
            var surface = top + wave.At(lane, clearance).Height;
            double start = h + r, end = surface + Below + r;
            if (start - end < 2 * r) continue; // too shallow for this bubble
            if (time is not { } t)
            {
                yield return (lane * w, Math.Max(end, h - StillHeights[i] * depth), r, 1);
                continue;
            }
            // Slow and steady, unless the water is so deep that the bubble would not reach the surface with a rest left.
            var speed = Math.Max(pill ? PillSpeed : PanelSpeed, (start - end) / (Periods[i] - MinRest));
            var y = start - (cycle - rise) * Periods[i] * speed;
            if (y <= end) continue; // resting until the next period
            var x = lane * w + (pill ? PillWobble : Wobble) * Math.Sin(Math.Tau * (WobbleHz * t + i * Offset));
            yield return (x, y, r, Math.Clamp((y - end) / FadeOut, 0, 1));
        }
    }

    /// <param name="time">Seconds for the bubbles' rise; null: still water.</param>
    /// <param name="pill">The collapsed pill's smaller bubbles.</param>
    public void Draw(DrawingContext dc, double w, double h, SurfaceWave wave, double? time = null, bool pill = false)
    {
        if (Fraction <= 0) return;
        double depth = Fraction * h, y = h - depth;
        var clearance = Math.Min(depth, y);
        var pool = new StreamGeometry();
        using (var c = pool.Open())
        {
            // End at the walls without stroking the sides. Interpolate the height and tangent together.
            const int count = 16;
            var last = wave.At(0, clearance);
            c.BeginFigure(new Point(0, y + last.Height), isFilled: true, isClosed: false);
            for (var i = 1; i <= count; i++)
            {
                var next = wave.At((double)i / count, clearance);
                c.BezierTo(new Point(w * (i - 2.0 / 3) / count, y + last.Height + last.Slope / (3 * count)),
                    new Point(w * (i - 1.0 / 3) / count, y + next.Height - next.Slope / (3 * count)),
                    new Point(w * i / count, y + next.Height), true, true);
                last = next;
            }
            c.LineTo(new Point(w, h), false, false);
            c.LineTo(new Point(0, h), false, false);
        }
        pool.Freeze();
        var fill = new LinearGradientBrush(ThemeManager.Mix(Colors.Fill, Colors.Edge, 0.24), Colors.Fill, 90);
        fill.Freeze();
        var edge = new Pen(new SolidColorBrush(Colors.Edge), 1.25);
        edge.Freeze();
        dc.DrawGeometry(fill, edge, pool);

        if (w < 32) return;
        dc.PushClip(pool);
        foreach (var (x, cy, r, alpha) in BubblesAt(w, h, wave, time, pill))
        {
            if (alpha <= 0) continue;
            dc.PushOpacity(alpha);
            dc.DrawEllipse(Inside, Ring, new Point(x, cy), r, r);
            dc.DrawEllipse(Shine, null, new Point(x - 0.35 * r, cy - 0.35 * r), 0.3 * r, 0.3 * r);
            dc.Pop();
        }
        dc.Pop();
    }

    // White at 45% for the ring, 8% inside and 75% for the highlight: light enough to read on any dark water.
    static readonly Brush Inside = Frozen(new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)));
    static readonly Brush Shine = Frozen(new SolidColorBrush(Color.FromArgb(191, 255, 255, 255)));
    static readonly Pen Ring = FrozenPen(new Pen(new SolidColorBrush(Color.FromArgb(115, 255, 255, 255)), 1));
    static Brush Frozen(Brush b) { b.Freeze(); return b; }
    static Pen FrozenPen(Pen p) { p.Freeze(); return p; }
}

/// <summary>Displacements have zero mean across the width, so rolling and tilting preserve the reading.</summary>
internal readonly record struct SurfaceWave(double Phase, double Amplitude, double Tilt)
{
    public (double Height, double Slope) At(double u, double clearance)
    {
        var x = Math.Tau * u;
        var (s, c) = Math.SinCos(x - Phase);
        var (s2, c2) = Math.SinCos(2 * x + 1.5 * Phase);
        var (rim, wall) = Math.SinCos(x);
        var scale = Math.Min(1, clearance / (2 + 1.3 * Amplitude + Math.Abs(Tilt)));
        return (scale * (-1.6 * wall + Amplitude * (s + .3 * s2) + Tilt * (2 * u - 1)),
            scale * (Math.Tau * (1.6 * rim + Amplitude * (c + .6 * c2)) + 2 * Tilt));
    }
}
