using System.Numerics;
using System.Windows;
using System.Windows.Media;
using QNotch.Core;

namespace QNotch.Theme.Liquid;

/// <summary>
/// The two clear looks of the style Liquid Glass (spec/themes.md, Liquid Glass (Windows), Colors): every theme color there is, for a window whose body is the glass
/// itself. <see cref="OnDark"/> has white text, <see cref="OnLight"/> dark text for light glass. Each is complete on its own: nothing is merged into it, and
/// <see cref="ThemeManager.WearClear"/> puts it in the place of what the notch window wore, never over it. The satellites, and menus and tooltips on dark glass, wear
/// the opaque look of <see cref="SurfaceStyles.Liquid"/> instead. Every brush is frozen.
/// </summary>
internal static class LiquidPalette
{
    /// <summary>Only in a clear look: the opaque card, for what must not let the backdrop through (<see cref="SolidCard"/>).</summary>
    public const string SolidCardKey = "NotchLiquidSolidCard";
    /// <summary>Only in the look for light glass: menus and tooltips opened from it are light too.</summary>
    public const string LightKey = "NotchLiquidLight";

    static ResourceDictionary? _onDark, _onLight;
    /// <summary>The one dictionary for dark glass: the same for every window and time.</summary>
    public static ResourceDictionary OnDark => _onDark ??= BuildDark();
    /// <summary>The one dictionary for light glass.</summary>
    public static ResourceDictionary OnLight => _onLight ??= BuildLight();

    static readonly Color Ink = Color.FromRgb(0x0B, 0x0B, 0x0D);

    /// <summary>White on dark glass. A card is a faint fill with a hairline as faint, not a second piece of glass.</summary>
    static ResourceDictionary BuildDark()
    {
        var style = SurfaceStyles.Liquid;
        const double card = 0.05, hover = 0.07;
        var brightest = Over(LiquidOptics.Dark(Vector3.One, LiquidOptics.DarkWhite, 0), Colors.White, hover);
        return new ResourceDictionary
        {
            [ThemeManager.StyleKey] = style,
            [SolidCardKey] = Solid(style.Card),
            ["SurfaceBrush"] = Solid(Colors.Black, Unseen),
            ["SurfaceRaisedBrush"] = Solid(style.Card), // drop-downs and notices stay opaque
            ["WindowBrush"] = Solid(style.Bottom),
            ["CardBrush"] = Solid(Colors.White, card),
            ["CardHoverBrush"] = Solid(Colors.White, hover),
            ["RimBrush"] = Brushes.Transparent, // the glass has its own edge
            ["StrokeBrush"] = Solid(Colors.White, 0.06),
            ["StrokeStrongBrush"] = Solid(Colors.White, 0.24),
            ["ControlBrush"] = Solid(Colors.White, 0.05),
            ["ControlHoverBrush"] = Solid(Colors.White, 0.08),
            ["ControlPressedBrush"] = Solid(Colors.White, 0.11),
            ["AccentBrush"] = Solid(style.Accent),
            ["AccentHoverBrush"] = Solid(Colors.White),
            ["AccentSoftBrush"] = Solid(style.Accent, 0.05),
            ["OnAccentBrush"] = Solid(Ink),
            ["ToggleKnobOnBrush"] = Solid(Ink),
            ["SelectedGlyphBrush"] = Solid(style.Accent),
            ["SelectedTextBrush"] = Solid(Colors.White),
            ["TextPrimaryBrush"] = Solid(Colors.White),
            ["TextSecondaryBrush"] = Solid(Color.FromRgb(0xF1, 0xF2, 0xF4)),
            ["TextTertiaryBrush"] = Solid(Color.FromRgb(0xEB, 0xEC, 0xEE)),
            ["DangerBrush"] = Solid(Readable(Color.FromRgb(0xFF, 0x6B, 0x6B), Colors.White, brightest)),
            ["SuccessBrush"] = Solid(Readable(Color.FromRgb(0x4C, 0xD9, 0x8C), Colors.White, brightest)),
            ["WarningBrush"] = Solid(Readable(Color.FromRgb(0xFF, 0xB7, 0x4D), Colors.White, brightest)),
            ["ScrollThumbBrush"] = Solid(Colors.White, 0.35),
        };
    }

    /// <summary>Near black on light glass, in the same parts: cards are lighter places, controls darker ones.</summary>
    static ResourceDictionary BuildLight()
    {
        const double card = 0.30, hover = 0.42;
        var darkest = LiquidOptics.Lit(Vector3.Zero, LiquidOptics.LightBlack) * LiquidOptics.LightBottom;
        var raised = Color.FromRgb(0xF1, 0xF2, 0xF4);
        return new ResourceDictionary
        {
            [ThemeManager.StyleKey] = SurfaceStyles.Liquid,
            [LightKey] = true,
            [SolidCardKey] = Solid(Color.FromRgb(0xFA, 0xFA, 0xFB)),
            ["SurfaceBrush"] = Solid(Colors.White, Unseen),
            ["SurfaceRaisedBrush"] = Solid(raised),
            ["WindowBrush"] = Solid(raised),
            ["CardBrush"] = Solid(Colors.White, card),
            ["CardHoverBrush"] = Solid(Colors.White, hover),
            ["RimBrush"] = Brushes.Transparent,
            ["StrokeBrush"] = Solid(Colors.Black, 0.05),
            ["StrokeStrongBrush"] = Solid(Colors.Black, 0.20),
            ["ControlBrush"] = Solid(Colors.Black, 0.05),
            ["ControlHoverBrush"] = Solid(Colors.Black, 0.08),
            ["ControlPressedBrush"] = Solid(Colors.Black, 0.12),
            ["AccentBrush"] = Solid(Color.FromRgb(0x1B, 0x1C, 0x1F)),
            ["AccentHoverBrush"] = Solid(Colors.Black),
            ["AccentSoftBrush"] = Solid(Colors.Black, 0.08),
            ["OnAccentBrush"] = Solid(Colors.White),
            ["ToggleKnobOnBrush"] = Solid(Colors.White),
            ["SelectedGlyphBrush"] = Solid(Color.FromRgb(0x1B, 0x1C, 0x1F)),
            ["SelectedTextBrush"] = Solid(Color.FromRgb(0x0A, 0x0A, 0x0C)),
            ["TextPrimaryBrush"] = Solid(Color.FromRgb(0x0A, 0x0A, 0x0C)),
            ["TextSecondaryBrush"] = Solid(Color.FromRgb(0x1E, 0x1F, 0x23)),
            ["TextTertiaryBrush"] = Solid(Color.FromRgb(0x29, 0x2B, 0x30)),
            ["DangerBrush"] = Solid(Readable(Color.FromRgb(0xD0, 0x00, 0x1B), Colors.Black, darkest)),
            ["SuccessBrush"] = Solid(Readable(Color.FromRgb(0x00, 0x80, 0x3C), Colors.Black, darkest)),
            ["WarningBrush"] = Solid(Readable(Color.FromRgb(0xB8, 0x42, 0x00), Colors.Black, darkest)),
            ["ScrollThumbBrush"] = Solid(Colors.Black, 0.35),
        };
    }

    /// <summary>The surface's own fill: too little to see, but there for the pointer, as clear pixels let clicks through.</summary>
    const double Unseen = 2 / 255.0;

    /// <summary>The card color for something that needs an opaque one (the Terminal, a color cut out of the card): the look's own opaque card on glass, the usual
    /// <c>CardBrush</c> everywhere else.</summary>
    public static Brush SolidCard(FrameworkElement e) => (Brush)(e.TryFindResource(SolidCardKey) ?? e.FindResource("CardBrush"));

    /// <summary>A state color mixed toward <paramref name="end"/> until it reads on <paramref name="under"/>.</summary>
    static Color Readable(Color c, Color end, Vector3 under)
    {
        var on = LiquidOptics.Luminance(under);
        for (var step = 0; step < 40; step++)
        {
            var mixed = ThemeManager.Mix(c, end, step * 0.025);
            var own = LiquidOptics.Luminance(Rgb(mixed));
            if ((Math.Max(own, on) + 0.05) / (Math.Min(own, on) + 0.05) >= 4.55) return mixed;
        }
        return end;
    }

    static Vector3 Rgb(Color c) => new Vector3(c.R, c.G, c.B) / 255;
    static Vector3 Over(Vector3 under, Color c, double alpha) => Vector3.Lerp(under, Rgb(c), (float)alpha);

    static SolidColorBrush Solid(Color c, double alpha = 1)
    {
        var b = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * alpha), c.R, c.G, c.B));
        b.Freeze();
        return b;
    }
}
