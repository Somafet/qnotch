using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using QNotch.Core;
using QNotch.Theme;
using QNotch.Theme.Liquid;

namespace QNotch.Shell.Settings;

/// <summary>What the tiles of the Style and Pet rows have in common (spec/themes.md, Tiles): a style's background, its colors and the check mark.</summary>
internal static class StyleTiles
{
    /// <summary>The dark palette's primary text, and the text on an accent: a style changes neither.</summary>
    static readonly Color Text = Color.FromRgb(0xF4, 0xF4, 0xF7), Ink = Color.FromRgb(0x0B, 0x0B, 0x0D);

    public static Color TextOf(ThemeFile theme) => theme.Pictures?.Text ?? Text;

    public static Brush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    /// <summary>A style's own brush, or for Default (null) the app's live one.</summary>
    public static void Fill(FrameworkElement e, DependencyProperty property, Brush? own, string live)
    {
        if (own is null) e.SetResourceReference(property, live);
        else e.SetValue(property, own);
    }

    /// <summary>The background and outline of a style in small. Null: Default.</summary>
    public static Border Surface(ThemeFile? theme)
    {
        var liquid = ReferenceEquals(theme, SurfaceStyles.Liquid);
        var surface = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) };
        Fill(surface, Border.BackgroundProperty, liquid ? LiquidPreview.Brush : theme is null ? null : ThemeManager.Background(theme), "SurfaceBrush");
        Fill(surface, Border.BorderBrushProperty, theme is null ? null : theme.IsGlass ? ThemeManager.Rim(theme) : Solid(theme.Border), "StrokeBrush");
        // Glass: the panel's reflection, catchlights and lower bevel, at the preview's size.
        if (!liquid && theme?.Glass is { } glass) surface.Child = new GlassSheen { Finish = glass, Closed = true, TopRadius = 8, BottomRadius = 8, Collapsed = 0 };
        return surface;
    }

    /// <summary>The check mark of the selected tile: light on a dark preview, dark on a light one.</summary>
    public static Grid Badge(ThemeFile? theme, RadioButton tile)
    {
        var disc = new Border { CornerRadius = new CornerRadius(7) };
        Fill(disc, Border.BackgroundProperty, theme is null ? null : Solid(TextOf(theme)), "TextPrimaryBrush");
        var check = UiKit.Glyph(Glyphs.Accept, 8);
        check.HorizontalAlignment = HorizontalAlignment.Center;
        check.VerticalAlignment = VerticalAlignment.Center;
        Fill(check, TextBlock.ForegroundProperty, theme is null ? null : Solid(theme.Pictures?.OnAccent ?? Ink), "SurfaceBrush");
        var badge = new Grid { Width = 14, Height = 14, Margin = new Thickness(0, 0, 4, 4), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Children = { disc, check } };
        badge.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(RadioButton.IsChecked)) { Source = tile, Converter = (IValueConverter)Application.Current.FindResource("BoolToVis") });
        return badge;
    }

    /// <summary>The name does not fit under the preview (the StyleTile template: 72 wide, 12 high, the padding free on each side) and ends in an ellipsis.</summary>
    public static bool Trimmed(string name, bool selected, Thickness padding)
    {
        var whole = new TextBlock { Text = name, FontFamily = (FontFamily)Application.Current.FindResource("UiFont"), FontSize = 12, FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal };
        whole.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return whole.DesiredSize.Width > 72 - padding.Left - padding.Right;
    }
}

/// <summary>The tiles as one radio group with one tab stop. The arrow keys move the focus; Space or Return selects.</summary>
internal sealed class TileGroup : WrapPanel
{
    public TileGroup() => KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.Contained);

    public IEnumerable<RadioButton> Tiles => Children.OfType<RadioButton>();

    /// <summary>The one tab stop: the tile with the focus, so Tab leaves the group from any tile, and otherwise the selected one, where Tab comes in.</summary>
    public void Rove()
    {
        var stop = Tiles.FirstOrDefault(t => t.IsKeyboardFocused) ?? Tiles.FirstOrDefault(t => t.IsChecked == true);
        foreach (var t in Tiles) t.IsTabStop = t == stop;
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        Rove();
    }

    protected override void OnIsKeyboardFocusWithinChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsKeyboardFocusWithinChanged(e);
        Rove();
    }

    /// <summary>Left and Right go through every tile in order, also past the end of a line; Up and Down go to the next line.</summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key is not (Key.Left or Key.Right) || e.OriginalSource is not RadioButton at) return;
        e.Handled = true;
        var tiles = Tiles.Where(t => t.Visibility == Visibility.Visible).ToList();
        var next = tiles.IndexOf(at) + (e.Key == Key.Left ? -1 : 1);
        if (next >= 0 && next < tiles.Count) tiles[next].Focus();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    sealed class Peer(TileGroup owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;
        protected override string GetClassNameCore() => nameof(StylePicker);
    }
}
