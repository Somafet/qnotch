using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;
using QNotch.Core;
using QNotch.Theme.Liquid;

namespace QNotch.Theme;

/// <summary>
/// Swaps the dark/light dictionary and (re)creates the accent brushes. All styles use DynamicResource so the swap is live.
/// A style (spec/themes.md) recolors the notch only: its brushes sit in a dictionary merged into each covered window and the pop-ups opened
/// from one, where they hide the app's. The Settings window, the tour and the dialogs are not covered, so they keep the user's Theme and Accent.
/// </summary>
public static class ThemeManager
{
    const string Palette = "pack://application:,,,/QNotch;component/Theme/Theme.";

    static bool? _dark;
    /// <summary>The app's own appearance: Settings, the tour and what QNotch exports.</summary>
    public static bool IsDark => _dark ?? true;
    /// <summary>The notch's palette before any local liquid glass override.</summary>
    public static bool IsNotchDark => _theme is null ? IsDark : _theme.Pictures?.Light != true;

    public static void Apply(GeneralSettings gs)
    {
        var res = Application.Current.Resources;
        var dark = gs.Theme switch { ThemeChoice.Dark => true, ThemeChoice.Light => false, _ => !SystemUsesLightTheme() };
        if (_dark != dark)
        {
            _dark = dark;
            var uri = new Uri(Palette + (dark ? "Dark" : "Light") + ".xaml");
            var dict = new ResourceDictionary { Source = uri };
            if (res.MergedDictionaries.Count > 0 && res.MergedDictionaries[0].Source?.OriginalString.Contains("Theme.") == true)
                res.MergedDictionaries[0] = dict;
            else res.MergedDictionaries.Insert(0, dict);
        }

        Color accent;
        try { accent = (Color)ColorConverter.ConvertFromString(gs.AccentColor); }
        catch { accent = Color.FromRgb(0x5B, 0x9D, 0xFF); }
        var lum = (0.299 * accent.R + 0.587 * accent.G + 0.114 * accent.B) / 255;
        res["AccentBrush"] = Frozen(accent);
        res["AccentHoverBrush"] = Frozen(Blend(accent, dark ? Colors.White : Colors.Black, 0.18));
        res["AccentSoftBrush"] = Frozen(Color.FromArgb(0x38, accent.R, accent.G, accent.B));
        var onAccent = lum > 0.55 ? Color.FromRgb(0x0B, 0x0B, 0x0D) : Colors.White;
        res["OnAccentBrush"] = Frozen(onAccent);
        res["ToggleKnobOnBrush"] = Frozen(dark ? onAccent : Colors.White); // Windows 11: dark knob in dark mode, white in light
        res["SelectedGlyphBrush"] = res["AccentBrush"];
    }

    // ---------- the notch's style ----------

    /// <summary>In a style's dictionary: its theme, so an element can tell that it sits in a covered window or pop-up.</summary>
    internal const string StyleKey = "NotchStyle";

    /// <summary>In a glass style's dictionary: its <see cref="GlassFinish"/>, while the glass lights its edges (not with increased contrast).
    /// <see cref="GlassLight"/> follows it.</summary>
    public const string GlassKey = "NotchGlass";

    /// <summary>In a picture theme's dictionary: its <see cref="ThemeFrames"/>, while they show (not with increased contrast).</summary>
    public const string FramesKey = "NotchFrames";

    /// <summary>Next to the frames: the <see cref="CacheMode"/> of what tilts in edit mode, so no gap shows between the pieces of a frame.</summary>
    public const string TiltedKey = "NotchTilted";

    /// <summary>The style dictionary an element has merged now.</summary>
    static readonly DependencyProperty WornProperty = DependencyProperty.RegisterAttached("Worn", typeof(ResourceDictionary), typeof(ThemeManager));

    /// <summary>The window's body is liquid glass now: the clear look it wears in place of the style's own colors (<see cref="WearClear"/>).</summary>
    static readonly DependencyProperty ClearProperty = DependencyProperty.RegisterAttached("Clear", typeof(ResourceDictionary), typeof(ThemeManager));

    static readonly BitmapCache Tilted = FrozenCache();
    static readonly List<WeakReference<Window>> Covered = [];
    static ResourceDictionary? _style, _darkPalette, _lightPalette;
    static ThemeFile? _theme;
    static bool _opaque, _contrast, _popups, _watching;

    /// <summary>Checks only: stand in for Windows' contrast theme and Transparency effects settings (null: ask Windows).</summary>
    internal static bool? ContrastOverride, TransparencyOffOverride;

    static bool Contrast => ContrastOverride ?? SystemParameters.HighContrast;

    /// <summary>The notch's style now (null: the app's own look).</summary>
    internal static ThemeFile? Style => _theme;
    /// <summary>Windows' Transparency effects is off, and a contrast theme is on: liquid glass gives way to both (spec/themes.md).</summary>
    internal static bool TransparencyIsOff => TransparencyOff();
    internal static bool ContrastIsOn => Contrast;
    /// <summary>After every <see cref="SetStyle"/> and every <see cref="RefreshTransparency"/>.</summary>
    internal static event Action? StyleChanged;

    /// <summary>Marks a window as part of the notch: it wears the style, now and after every change.</summary>
    public static void Cover(Window w)
    {
        if (!_popups)
        {
            // Menus and tooltips live outside their window's resource tree: they take the style of what they open from.
            _popups = true;
            EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((s, _) => DressPopup((ContextMenu)s, ((ContextMenu)s).PlacementTarget)));
            EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler((s, _) => DressPopup((ToolTip)s, ((ToolTip)s).PlacementTarget)));
        }
        Covered.RemoveAll(r => !r.TryGetTarget(out _));
        Covered.Add(new(w));
        Dress(w, Of(w));
    }

    static ResourceDictionary? Of(Window w) => (ResourceDictionary?)w.GetValue(ClearProperty) ?? _style;

    /// <summary>Liquid glass is drawn under the window, or no longer (null): it swaps its whole look for that clear one, or back for the style's.</summary>
    internal static void WearClear(Window w, ResourceDictionary? look)
    {
        w.SetValue(ClearProperty, look);
        Dress(w, Of(w));
    }

    /// <summary>Glass and frames give way to a contrast theme.</summary>
    static bool Yields(ThemeFile? theme) => theme is { IsGlass: true } or { Pictures: not null };
    static bool UsesTransparency(ThemeFile theme) => theme.Opacity < 100 || theme.Pictures?.Level is not null;

    /// <summary>Recolors the notch with <paramref name="theme"/>, or gives it the app's own look back (null).</summary>
    public static void SetStyle(ThemeFile? theme)
    {
        if (!_watching)
        {
            // A contrast theme turns the glass into its plain colors, live (spec/themes.md, Glass).
            _watching = true;
            SystemParameters.StaticPropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SystemParameters.HighContrast)) Application.Current?.Dispatcher.BeginInvoke(RefreshTransparency);
            };
        }
        _theme = theme;
        _opaque = theme is not null && UsesTransparency(theme) && TransparencyOff();
        _contrast = Yields(theme) && Contrast;
        _style = theme is null ? null : StyleBrushes(theme, _opaque, _contrast);
        foreach (var r in Covered)
            if (r.TryGetTarget(out var w)) Dress(w, Of(w));
        StyleChanged?.Invoke();
    }

    /// <summary>Windows colors changed: a see-through style is drawn opaque while Transparency effects is off, and glass is plain in a contrast theme.</summary>
    public static void RefreshTransparency()
    {
        if (_theme is null) return;
        if ((UsesTransparency(_theme) && TransparencyOff() != _opaque) || (Yields(_theme) && Contrast != _contrast)) SetStyle(_theme);
        else StyleChanged?.Invoke();
    }

    /// <summary>The notch's menus and tooltips wear its style. On light glass they take its look, whose raised parts are opaque.</summary>
    static void DressPopup(FrameworkElement popup, UIElement? from)
    {
        var e = _style is null ? null : from as FrameworkElement;
        Dress(popup, e?.TryFindResource(StyleKey) is null ? null : e.TryFindResource(LiquidPalette.LightKey) is null ? _style : LiquidPalette.OnLight);
    }

    static void Dress(FrameworkElement e, ResourceDictionary? style)
    {
        var worn = (ResourceDictionary?)e.GetValue(WornProperty);
        if (worn == style) return;
        var merged = e.Resources.MergedDictionaries;
        var at = worn is null ? -1 : merged.IndexOf(worn);
        if (style is null) { if (at >= 0) merged.RemoveAt(at); }
        else if (at >= 0) merged[at] = style; // one swap, so the tree is recolored once
        else merged.Add(style);
        e.SetValue(WornProperty, style);
    }

    /// <summary>The base palette with the style's colors over it (spec/themes.md, How the values are used, and Glass). Frozen: built once per change.</summary>
    /// <param name="contrast">A contrast theme is on and the style is glass or has pictures: its version 1 values at opacity 100, outlined in the strong border.</param>
    static ResourceDictionary StyleBrushes(ThemeFile t, bool opaque, bool contrast)
    {
        var light = t.Pictures?.Light == true;
        var palette = light
            ? _lightPalette ??= new ResourceDictionary { Source = new Uri(Palette + "Light.xaml") }
            : _darkPalette ??= new ResourceDictionary { Source = new Uri(Palette + "Dark.xaml") };
        var onAccent = Frozen(t.Pictures?.OnAccent ?? Color.FromRgb(0x0B, 0x0B, 0x0D));
        var stronger = light ? Colors.Black : Colors.White;
        var lit = t.IsGlass && !contrast;
        var accent = lit ? GlassAccent(t.Accent) : t.Accent;
        var dict = new ResourceDictionary
        {
            MergedDictionaries = { palette },
            [StyleKey] = t,
            ["SurfaceBrush"] = Background(t, opaque || contrast),
            ["SurfaceRaisedBrush"] = Frozen(t.Card),
            ["CardBrush"] = Frozen(t.Card),
            ["CardHoverBrush"] = Frozen(Mix(t.Card, 0.04)),
            // Glass: cards are set into it, darker at the top edge and catching the rim's light at the bottom one.
            ["StrokeBrush"] = lit ? Inset(t) : Frozen(t.Border),
            // The outline of the notch itself: the rim for glass, the strong border when contrast asks for a plain one.
            ["RimBrush"] = lit ? Rim(t) : contrast ? Frozen(Mix(t.Border, stronger, 0.12)) : Frozen(t.Border),
            ["StrokeStrongBrush"] = Frozen(Mix(t.Border, stronger, 0.12)),
            ["AccentBrush"] = Frozen(accent),
            ["AccentHoverBrush"] = Frozen(Mix(accent, stronger, 0.18)),
            ["AccentSoftBrush"] = Frozen(Color.FromArgb(0x38, accent.R, accent.G, accent.B)),
            ["OnAccentBrush"] = onAccent,
            ["ToggleKnobOnBrush"] = onAccent,
            ["SelectedGlyphBrush"] = Frozen(accent),
        };
        if (t.Pictures is { } p)
        {
            if (p.Rounded) dict["UiFont"] = new FontFamily("Calibri, Segoe UI Variable Text, Segoe UI");
            // Both the card and everything behind it have passed the same text contrast checks.
            if (p.Level is not null && !contrast && !opaque && !p.Frames.ContainsKey("card"))
            {
                dict[LiquidPalette.SolidCardKey] = dict["CardBrush"];
                dict["CardBrush"] = Frozen(t.Card with { A = 153 });
                dict["CardHoverBrush"] = Frozen(Mix(t.Card, PictureTheme.CardHover) with { A = 153 });
            }
            // Its own text colors, and the state colors as readable as they are on the app's own cards (spec/picture-themes.md, Readable).
            dict["TextPrimaryBrush"] = dict["SelectedTextBrush"] = Frozen(p.Text);
            dict["TextSecondaryBrush"] = Frozen(p.TextSecondary);
            dict["TextTertiaryBrush"] = Frozen(p.TextTertiary);
            foreach (var key in (string[])["DangerBrush", "SuccessBrush", "WarningBrush"])
                dict[key] = Frozen(Core.Contrast.Lifted(((SolidColorBrush)palette[key]).Color, p.Surfaces, light));
            if (!contrast && p.Frames.Count > 0)
            {
                dict[FramesKey] = new ThemeFrames(p);
                dict[TiltedKey] = Tilted;
                // What is chosen stands on the accent's picture instead of a soft tint of it.
                if (p.Frames.ContainsKey("accent")) dict["SelectedTextBrush"] = dict["SelectedGlyphBrush"] = onAccent;
            }
        }
        if (lit)
        {
            // Text stays readable on the reflection's brightest tint, #44446A (spec/themes.md, Readable light).
            dict["TextSecondaryBrush"] = Frozen(GlassSecondary);
            dict["TextTertiaryBrush"] = Frozen(GlassTertiary);
            dict[GlassKey] = t.Glass;
        }
        return ReferenceEquals(t, SurfaceStyles.Liquid) ? Alone(dict) : dict;
    }

    /// <summary>The same look as one dictionary with nothing merged: Liquid Glass has every color itself, opaque as well as clear.</summary>
    static ResourceDictionary Alone(ResourceDictionary look)
    {
        var all = new ResourceDictionary();
        foreach (var under in look.MergedDictionaries)
            foreach (var key in under.Keys) all[key] = under[key];
        foreach (var key in look.Keys) all[key] = look[key];
        return all;
    }

    /// <summary>A glass style's rim: <c>rimStart</c> at the top of whatever it outlines to <c>rimEnd</c> at its bottom, at <c>0.35 + 0.65 × sheen / 100</c>.</summary>
    public static LinearGradientBrush Rim(ThemeFile t)
    {
        var g = t.Glass ?? throw new ArgumentException("Not a glass style", nameof(t));
        var b = new LinearGradientBrush(g.RimStart, g.RimEnd, new Point(0, 0), new Point(0, 1)) { Opacity = RimAlpha(g) };
        b.Freeze();
        return b;
    }

    public static double RimAlpha(GlassFinish g) => 0.35 + 0.65 * g.Sheen / 100.0;

    /// <summary>The outline of a card set into glass: <c>mix(border, #000000, 0.4)</c> at its top to <c>mix(border, rimEnd, 0.2)</c> at its bottom.</summary>
    public static LinearGradientBrush Inset(ThemeFile t)
    {
        var g = t.Glass ?? throw new ArgumentException("Not a glass style", nameof(t));
        var b = new LinearGradientBrush(Mix(t.Border, Colors.Black, 0.4), Mix(t.Border, g.RimEnd, 0.2), new Point(0, 0), new Point(0, 1));
        b.Freeze();
        return b;
    }

    // ---------- readable light (spec/themes.md, Readable light) ----------

    /// <summary>The brightest the glass tint gets under text, as rendered: the cap of <see cref="Bounded"/>.</summary>
    public static readonly Color GlassCap = Color.FromRgb(68, 68, 106);
    /// <summary>Secondary and tertiary text on glass, in place of #A1A1AD and #6F6F7B.</summary>
    public static readonly Color GlassSecondary = Color.FromRgb(0xBF, 0xC1, 0xD0), GlassTertiary = Color.FromRgb(0x9B, 0x9B, 0xAD);

    /// <summary><c>E(c)</c>: a light color scaled toward black, keeping its hue, until it fits 68, 68, 106; a channel of 0 sets no limit.</summary>
    public static Color Bounded(Color c)
    {
        double k = 1;
        if (c.R > 0) k = Math.Min(k, 68.0 / c.R);
        if (c.G > 0) k = Math.Min(k, 68.0 / c.G);
        if (c.B > 0) k = Math.Min(k, 106.0 / c.B);
        byte S(byte v) => (byte)Math.Round(v * k, MidpointRounding.AwayFromZero);
        return Color.FromRgb(S(c.R), S(c.G), S(c.B));
    }

    /// <summary>The glass accent: <paramref name="accent"/> when it reaches 4.5:1 on <see cref="GlassCap"/>, otherwise mixed toward white in steps of 0.05
    /// until it does.</summary>
    public static Color GlassAccent(Color accent) => GlassAccent(accent, out _);

    /// <param name="lift">The <c>t</c> of the mix, 0 when the accent is used as it is.</param>
    public static Color GlassAccent(Color accent, out double lift)
    {
        for (var step = 0; step <= 20; step++)
        {
            lift = step * 0.05;
            var c = step == 0 ? accent : Mix(accent, Colors.White, lift);
            if (ContrastRatio(c, GlassCap) >= 4.5) return c;
        }
        lift = 1;
        return Colors.White;
    }

    /// <summary>The WCAG contrast ratio of two opaque sRGB colors.</summary>
    public static double ContrastRatio(Color a, Color b) => Core.Contrast.Ratio(a, b);

    /// <summary>The style's background: a vertical gradient over the height of whatever it fills, see-through as the style says.</summary>
    public static LinearGradientBrush Background(ThemeFile t, bool opaque = false)
    {
        var b = new LinearGradientBrush(t.Top, t.Bottom, new Point(0, 0), new Point(0, 1)) { Opacity = opaque ? 1 : t.Opacity / 100.0 };
        b.Freeze();
        return b;
    }

    /// <summary>Toward white, each channel rounded to the nearest integer: the same colors as on macOS.</summary>
    static Color Mix(Color c, double t) => Mix(c, Colors.White, t);

    /// <summary><c>mix(a, b, t)</c> of the contract: <c>a + (b - a) × t</c> per sRGB channel, rounded to the nearest integer.</summary>
    public static Color Mix(Color a, Color b, double t)
    {
        byte M(byte x, byte y) => (byte)Math.Round(x + (y - x) * t, MidpointRounding.AwayFromZero);
        return Color.FromRgb(M(a.R, b.R), M(a.G, b.G), M(a.B, b.B));
    }

    static bool TransparencyOff() => TransparencyOffOverride ?? Personalize("EnableTransparency") == 0;

    static SolidColorBrush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    static BitmapCache FrozenCache() { var c = new BitmapCache(2); c.Freeze(); return c; } // twice the pixels: sharp while it turns

    static Color Blend(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    static bool SystemUsesLightTheme() => Personalize("AppsUseLightTheme") is { } v && v != 0;

    static int? Personalize(string name)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue(name) as int?;
        }
        catch { return null; }
    }
}
