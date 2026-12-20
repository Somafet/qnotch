using System.Numerics;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QNotch.Theme.Liquid;

/// <summary>
/// The Liquid Glass tile in Settings (spec/themes.md, Choosing it): a small pane of light glass over a drawn background of three colors, bent, toned and lit with the
/// glass's own formulas. Worked out once, when Settings first shows it, from nothing but these numbers: it shows nothing of the screen.
/// </summary>
internal static class LiquidPreview
{
    /// <summary>The tile in DIPs, and the picture's pixels for each: sharp up to 300%.</summary>
    const int Width = 72, Height = 44, Scale = 3;
    /// <summary>The pane hangs from the top edge like the notch, this far from the sides and the bottom; its corners, and how deep its curved edge is.</summary>
    const double Inset = 4, Radius = 8, Depth = 10;
    /// <summary>The bend at this size, as a share of the real one.</summary>
    const double Bend = 0.15;

    static Brush? _brush;
    public static Brush Brush => _brush ??= Make();

    static ImageBrush Make()
    {
        const int w = Width * Scale, h = Height * Scale;
        var pixels = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var c = Vector3.Clamp(At((x + 0.5) / Scale, (y + 0.5) / Scale), Vector3.Zero, Vector3.One) * 255;
                var i = (y * w + x) * 4;
                (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = ((byte)MathF.Round(c.Z), (byte)MathF.Round(c.Y), (byte)MathF.Round(c.X), 255);
            }
        var brush = new ImageBrush(BitmapSource.Create(w, h, 96 * Scale, 96 * Scale, PixelFormats.Bgr32, null, pixels, w * 4));
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        brush.Freeze();
        return brush;
    }

    /// <summary>The color at a point, 0 to 1.</summary>
    static Vector3 At(double x, double y)
    {
        // How far inside the pane's outline, and which way its edge faces.
        double half = Width / 2.0 - Inset - Radius, dx = x - Width / 2.0, dy = y - (Height - Inset - Radius);
        double outX = Math.Max(0, Math.Abs(dx) - half), outY = Math.Max(0, dy);
        var corner = outX > 0 && outY > 0;
        var away = Math.Sqrt(outX * outX + outY * outY);
        double fromSide = half + Radius - Math.Abs(dx), fromBottom = Radius - dy;
        var inside = corner ? Radius - away : Math.Min(fromSide, fromBottom);
        var side = fromSide < fromBottom;
        double nx = corner ? Math.Sign(dx) * outX / away : side ? Math.Sign(dx) : 0, ny = corner ? outY / away : side ? 0 : 1;

        var around = Background(x, y) * (float)(1 - 0.3 * Math.Exp(-Math.Max(0, -inside) / 1.6)); // its shadow
        if (inside <= -0.5) return around;
        var bend = Bend * LiquidOptics.Bend(Math.Max(0, inside), Depth, LiquidLook.Standard.Ior);
        var glass = LiquidOptics.Lit(Background(x - nx * bend, y - ny * bend), LiquidOptics.LightBlack);
        var facing = nx * 0.62 + ny * 0.78;
        var line = Math.Clamp(1.4 - Math.Max(0, inside), 0, 1) * (0.7 + 0.3 * Math.Pow(facing, 4));
        glass = Vector3.Lerp(glass, Vector3.One, (float)line);
        return Vector3.Lerp(around, glass, (float)Math.Clamp(inside * Scale + 0.5, 0, 1));
    }

    static readonly Vector3 Blue = new(0.16f, 0.45f, 0.98f), Violet = new(0.60f, 0.30f, 0.95f), Coral = new(1f, 0.42f, 0.40f);

    /// <summary>What lies behind the pane: blue to violet, with a coral disc whose edge shows the bend.</summary>
    static Vector3 Background(double x, double y)
    {
        var c = Vector3.Lerp(Blue, Violet, (float)Math.Clamp(x / Width * 0.7 + y / Height * 0.3, 0, 1));
        var from = Math.Sqrt((x - 57) * (x - 57) + (y - 33) * (y - 33));
        return Vector3.Lerp(c, Coral, (float)Math.Clamp((17 - from) / 1.2 + 0.5, 0, 1));
    }
}
