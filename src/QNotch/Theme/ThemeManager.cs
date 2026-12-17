using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;
using QNotch.Core;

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
    /// <summary>The notch's appearance: a style is always dark.</summary>
    public static bool IsNotchDark => _style is not null || IsDark;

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
    }

    // ---------- the notch's style ----------

    /// <summary>In a style's dictionary: its theme, so an element can tell that it sits in a covered window or pop-up.</summary>
    const string StyleKey = "NotchStyle";

    /// <summary>The style dictionary an element has merged now.</summary>
    static readonly DependencyProperty WornProperty = DependencyProperty.RegisterAttached("Worn", typeof(ResourceDictionary), typeof(ThemeManager));

    static readonly List<WeakReference<Window>> Covered = [];
    static ResourceDictionary? _style, _darkPalette;
    static ThemeFile? _theme;
    static bool _opaque, _popups;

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
        Dress(w, _style);
    }

    /// <summary>Recolors the notch with <paramref name="theme"/>, or gives it the app's own look back (null).</summary>
    public static void SetStyle(ThemeFile? theme)
    {
        _theme = theme;
        _opaque = theme is { Opacity: < 100 } && TransparencyOff();
        _style = theme is null ? null : StyleBrushes(theme, _opaque);
        foreach (var r in Covered)
            if (r.TryGetTarget(out var w)) Dress(w, _style);
    }

    /// <summary>Windows colors changed: a see-through style is drawn opaque while Transparency effects is off.</summary>
    public static void RefreshTransparency()
    {
        if (_theme is { Opacity: < 100 } && TransparencyOff() != _opaque) SetStyle(_theme);
    }

    static void DressPopup(FrameworkElement popup, UIElement? from) =>
        Dress(popup, _style is not null && (from as FrameworkElement)?.TryFindResource(StyleKey) is not null ? _style : null);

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

    /// <summary>The dark palette with the style's colors over it (spec/themes.md, How the values are used). Frozen: built once per change.</summary>
    static ResourceDictionary StyleBrushes(ThemeFile t, bool opaque)
    {
        _darkPalette ??= new ResourceDictionary { Source = new Uri(Palette + "Dark.xaml") };
        var onAccent = Frozen(Color.FromRgb(0x0B, 0x0B, 0x0D));
        return new ResourceDictionary
        {
            MergedDictionaries = { _darkPalette },
            [StyleKey] = t,
            ["SurfaceBrush"] = Background(t, opaque),
            ["SurfaceRaisedBrush"] = Frozen(t.Card),
            ["CardBrush"] = Frozen(t.Card),
            ["CardHoverBrush"] = Frozen(Mix(t.Card, 0.04)),
            ["StrokeBrush"] = Frozen(t.Border),
            ["StrokeStrongBrush"] = Frozen(Mix(t.Border, 0.12)),
            ["AccentBrush"] = Frozen(t.Accent),
            ["AccentHoverBrush"] = Frozen(Mix(t.Accent, 0.18)),
            ["AccentSoftBrush"] = Frozen(Color.FromArgb(0x38, t.Accent.R, t.Accent.G, t.Accent.B)),
            ["OnAccentBrush"] = onAccent,
            ["ToggleKnobOnBrush"] = onAccent,
        };
    }

    /// <summary>The style's background: a vertical gradient over the height of whatever it fills, see-through as the style says.</summary>
    public static LinearGradientBrush Background(ThemeFile t, bool opaque = false)
    {
        var b = new LinearGradientBrush(t.Top, t.Bottom, new Point(0, 0), new Point(0, 1)) { Opacity = opaque ? 1 : t.Opacity / 100.0 };
        b.Freeze();
        return b;
    }

    /// <summary>Toward white, each channel rounded to the nearest integer: the same colors as on macOS.</summary>
    static Color Mix(Color c, double t)
    {
        byte M(byte v) => (byte)Math.Round(v + (255 - v) * t, MidpointRounding.AwayFromZero);
        return Color.FromRgb(M(c.R), M(c.G), M(c.B));
    }

    static bool TransparencyOff() => Personalize("EnableTransparency") == 0;

    static SolidColorBrush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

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
