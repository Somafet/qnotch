using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;

namespace QNotch.Theme.Liquid;

/// <summary>How the liquid glass looks (spec/themes.md, Liquid glass (Windows)). Lengths are in DIPs. Only the checks use another one than <see cref="Standard"/>.</summary>
internal sealed record LiquidLook
{
    public static readonly LiquidLook Standard = new();

    /// <summary>Index of refraction. 1 is air: nothing moves, which makes the blur-only control.</summary>
    public double Ior { get; init; } = 1.35;
    /// <summary>How deep the curved edge is: light bends from the outline to here and goes straight through further in.</summary>
    public double Depth { get; init; } = 34;
    /// <summary>The color split, as a share of the bend.</summary>
    public double Spread { get; init; } = 0.06;
    /// <summary>The blur in the body, as a Gaussian's sigma. The outline keeps the backdrop sharp, but for the antialiasing.</summary>
    public double Blur { get; init; } = 2.4;
    /// <summary>The light on the edges and the shadows, 0 to 1.</summary>
    public double Light { get; init; } = 1;
    /// <summary>The glass's tone (<see cref="LiquidOptics.Dark"/> or <see cref="LiquidOptics.Lit"/>), 0 to 1.</summary>
    public double Dim { get; init; } = 1;
    /// <summary>How much of the blur there is in the body, 0 to 1.</summary>
    public double Frost { get; init; } = 1;

    /// <summary>The same glass without refraction.</summary>
    public LiquidLook BlurOnly => this with { Ior = 1, Spread = 0 };
    /// <summary>Only the lens: what the displacement is measured on.</summary>
    public LiquidLook LensOnly => this with { Spread = 0, Blur = 0.01, Light = 0, Dim = 0, Frost = 0 };
}

/// <summary>One piece of glass in the window, in pixels: exactly the notch's own rectangle and corners. <see cref="Rim"/> is how far from its outline the clear edge
/// takes to become the body, <see cref="Bend"/> the strength of its lens (<see cref="LiquidOptics.Reach"/> at full size).</summary>
internal readonly record struct LiquidShape(Rect Box, double Radius, double Depth, double Ior, double Rim, double Bend);

/// <summary>What is drawn: the window's place on the display and the glass in it. <see cref="Glance"/> is null without a glance strip.</summary>
/// <param name="Left">The window's corner relative to the display's, in pixels, like <paramref name="Top"/>.</param>
internal sealed record LiquidFrame(int Left, int Top, int Width, int Height, double Scale, LiquidShape Surface, LiquidShape? Glance)
{
    /// <summary>The part whose background decides between light and dark glass, in pixels of the window; null: the surface itself. While the notch opens it is the whole
    /// panel from the first moment, so the glass turns once and not on the way.</summary>
    public Rect? Judged { get; init; }

    /// <summary><see cref="Judged"/> as far as the window goes.</summary>
    public Rect Judge() => Rect.Intersect(Judged ?? Surface.Box, new Rect(0, 0, Width, Height));

    /// <summary>Every pixel the glass and its shadow can touch.</summary>
    public Area Region()
    {
        var all = Surface.Box;
        if (Glance is { } g) all.Union(g.Box);
        all.Inflate(10 * Scale, 10 * Scale);
        return new Area((int)Math.Floor(all.Left), (int)Math.Floor(all.Top), (int)Math.Ceiling(all.Right), (int)Math.Ceiling(all.Bottom)).Clip(Width, Height);
    }

    /// <summary>Every pixel the glass can show something of, in the window: <see cref="Region"/> and what the blur reads past it.</summary>
    public Area Sampled(LiquidLook look) => Region().Grow((int)Math.Ceiling(look.Blur * 3 * Scale) + 4).Clip((Width + 3) / 4 * 4, (Height + 3) / 4 * 4);

    /// <summary><see cref="Sampled"/> on a display of that size. Past the display's edge the glass goes on with the edge's own pixels, so they count too.</summary>
    public Area Watched(LiquidLook look, int width, int height)
    {
        var a = Sampled(look);
        return new(Math.Clamp(a.Left + Left, 0, width - 1), Math.Clamp(a.Top + Top, 0, height - 1), Math.Clamp(a.Right + Left - 1, 0, width - 1) + 1, Math.Clamp(a.Bottom + Top - 1, 0, height - 1) + 1);
    }
}

/// <summary>The numbers of the liquid glass, shared by the shader's constants, the notch window and the checks.</summary>
internal static class LiquidOptics
{
    /// <summary>The bend at the lens's outline is this many DIPs times the tangent of the light's turn (50 * sqrt(2), from the lens this one is adapted from).</summary>
    public const double Reach = 70.7106781;

    /// <summary>The place a backdrop pixel seen <paramref name="inside"/> DIPs from the outline comes from, in DIPs further toward the middle.</summary>
    /// <param name="strength">Less than <see cref="Reach"/> for a shape without room for the whole bend.</param>
    public static double Bend(double inside, double depth, double ior, double strength = Reach)
    {
        var x = Math.Clamp(1 - inside / depth, 0, 1);
        x *= x;
        return strength * Math.Tan(Math.Asin(x) - Math.Asin(x / ior));
    }

    /// <summary>The strength at which the outline shows the backdrop from at most <paramref name="reach"/> DIPs inside. It keeps a small shape from looking past its
    /// far side and leaves the bend its gradual fall.</summary>
    public static double Strength(double reach, double ior) => ior <= 1 ? Reach : Math.Min(Reach, reach / Math.Tan(Math.PI / 2 - Math.Asin(1 / ior)));

    /// <summary>The glass of a notch surface: its own outline, with the lens inside it.</summary>
    /// <param name="surface">The surface in the window, in DIPs.</param>
    /// <param name="open">Its top is the display's edge, so the glass has no edge there.</param>
    public static LiquidShape Shape(Rect surface, double radius, bool open, double scale, LiquidLook look)
    {
        // A lens only as deep as the shape has room for, and no stronger than keeps its light inside the shape.
        var room = open ? surface.Height * 0.62 : surface.Height / 2;
        var depth = Math.Clamp(room, 0.5, look.Depth);
        // Clear at the outline, the body from where content may begin.
        var grown = Math.Clamp((surface.Height - Shell.NotchWindow.PillH) / 120, 0, 1);
        var rim = Math.Min(open ? 10 + 8 * grown : 5, surface.Height * 0.27);
        var box = surface;
        if (open) // far enough up that the top has neither an edge nor a lens
        {
            var up = look.Depth + radius + 8;
            box = new Rect(box.X, surface.Top - up, box.Width, surface.Height + up);
        }
        box.Scale(scale, scale);
        return new(box, radius * scale, depth * scale, look.Ior, rim * scale, Strength(room, look.Ior) * scale);
    }

    // ---------- readable by construction ----------

    /// <summary>Dark glass, for white text: how bright white gets behind it. Light glass, for dark text: how dark black gets.</summary>
    public const float DarkWhite = 0.365f, LightBlack = 0.61f;
    /// <summary>Dark glass's own light, at its top and at its bottom: it shows over black.</summary>
    public const float GlowTop = 0.10f, GlowBottom = 0.05f;
    /// <summary>Both are lit from above: the share of their brightness at their top and at their bottom.</summary>
    public const float DarkTop = 1, DarkBottom = 0.88f, LightTop = 0.99f, LightBottom = 0.955f;

    /// <summary>The glass is light where what is behind it is at least this bright on average, and stays as it is that close to it.</summary>
    public const float LightFrom = 0.48f, Steady = 0.05f;

    static readonly Vector3 Luma = new(0.2126f, 0.7152f, 0.0722f);

    static Vector3 Pow(Vector3 c, float by) => new(MathF.Pow(c.X, by), MathF.Pow(c.Y, by), MathF.Pow(c.Z, by));

    /// <summary>The shader's Brightness, for a color as the display encodes it (0 to 1).</summary>
    public static float Brightness(Vector3 c) => MathF.Pow(MathF.Max(Vector3.Dot(Pow(c, 2.2f), Luma), 1e-9f), 1 / 2.2f);

    static float Bounded(float v, float most) => v / MathF.Pow(1 + MathF.Pow(v, 4) * (1 / MathF.Pow(most, 4) - 1), 0.25f);

    /// <summary>The shader's dark glass: what is behind keeps its hue, white ends at <paramref name="white"/>, and <paramref name="glow"/> is its own light.</summary>
    public static Vector3 Dark(Vector3 c, float white, float glow)
    {
        float l = Brightness(c), f = Bounded(l, white);
        return c * (f / MathF.Max(l, 1e-4f)) + new Vector3(glow * (1 - f / white));
    }

    /// <summary>The shader's Lit: what is behind gets brighter in its own hue, then white light does the rest, and black ends at <paramref name="black"/>.</summary>
    public static Vector3 Lit(Vector3 c, float black)
    {
        var light = Pow(c, 2.2f);
        float f = 1 - Bounded(1 - Brightness(c), 1 - black), to = MathF.Pow(f, 2.2f), from = Vector3.Dot(light, Luma);
        var gain = Math.Clamp(MathF.Min(to / MathF.Max(from, 1e-4f), 1 / MathF.Max(MathF.Max(light.X, MathF.Max(light.Y, light.Z)), 1e-4f)), 1, 10);
        return Pow(Vector3.Lerp(light * gain, Vector3.One, Math.Clamp((to - from * gain) / MathF.Max(1 - from * gain, 1e-4f), 0, 1)), 1 / 2.2f);
    }

    /// <summary>WCAG relative luminance.</summary>
    public static double Luminance(Vector3 c)
    {
        static double Lin(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        return 0.2126 * Lin(c.X) + 0.7152 * Lin(c.Y) + 0.0722 * Lin(c.Z);
    }
}

/// <summary>The shader's constants, in its layout.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct LiquidConstants
{
    public Vector2 Origin, SourceSize, Size;
    public float Dpr, White;
    public Vector2 Step;
    public float Sigma, Shade;
    public float Spread, Light, Dim, Frost;
    public Vector4 Tone, Fall, Judged, Limit;
    public Vector4 BoxA, LensA, RimA, BoxB, LensB, RimB;
}
