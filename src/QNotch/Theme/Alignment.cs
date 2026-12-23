using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace QNotch.Theme;

/// <summary>Where the words and icons of an element are drawn, for the alignment rules (spec/ui-conventions.md, Alignment). A font's line box is no
/// help there: it keeps room for descenders, so the capitals of a line centred by its box sit up to a unit low.</summary>
internal static class Ink
{
    static readonly Dictionary<(FontFamily, FontStyle, FontWeight, FontStretch), double> Caps = [];

    /// <summary>A line of words with something in it. An icon is no text: its glyph fills the font's square, so its box is already its middle.</summary>
    public static bool IsText(DependencyObject o) => Words(o) is { Length: > 0 } words && !IsIcon(words);

    static string? Words(DependencyObject o) => o switch { TextBlock t => t.Text, CachedText c => c.Content, _ => null };

    static bool IsIcon(string text) => text[0] is >= '\uE000' and <= '\uF8FF';

    /// <summary>How far under its top a measured line of words stands on.</summary>
    public static double Baseline(FrameworkElement text) => text is CachedText c ? c.BaselineOffset : ((TextBlock)text).BaselineOffset;

    /// <summary>How far under its top the middle of a line's capitals is.</summary>
    public static double CapsMiddle(FrameworkElement text)
    {
        var (family, style, weight, stretch, size) = text is CachedText c
            ? (c.FontFamily, c.FontStyle, c.FontWeight, c.FontStretch, c.FontSize)
            : (((TextBlock)text).FontFamily, ((TextBlock)text).FontStyle, ((TextBlock)text).FontWeight, ((TextBlock)text).FontStretch, ((TextBlock)text).FontSize);
        var key = (family, style, weight, stretch);
        if (!Caps.TryGetValue(key, out var caps)) Caps[key] = caps = new Typeface(family, style, weight, stretch).CapsHeight;
        return Baseline(text) - caps * size / 2;
    }

    /// <summary>The showing words and icons under an element that stand beside each other. None where they are stacked, and none of a frame inside.</summary>
    public static IEnumerable<FrameworkElement> Line(DependencyObject o)
    {
        if (o is UIElement { Visibility: Visibility.Collapsed }) yield break;
        if (Words(o) is { } words) { if (words.Length > 0) yield return (FrameworkElement)o; yield break; }
        if (o is StackPanel { Orientation: Orientation.Vertical, Children.Count: > 1 }) yield break;
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(o); i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(o, i);
            if (child is FramedBorder) continue;
            foreach (var part in Line(child)) yield return part;
        }
    }

    public static double Snap(double v, double scale) => Math.Round(v * scale, MidpointRounding.AwayFromZero) / scale;
}

/// <summary>
/// Things beside each other whose words stand on one line, whatever their sizes (spec/ui-conventions.md, Alignment). The first with words, or
/// the one marked <see cref="LeadProperty"/>, is centred and gives the line; an icon or a control is centred. Only the lead and controls give
/// it height, so a larger clock or an icon beside the lead does not move it.
/// </summary>
public sealed class BaselineRow : Panel
{
    public static readonly DependencyProperty LeadProperty = DependencyProperty.RegisterAttached("Lead", typeof(bool), typeof(BaselineRow), new(false));
    public static void SetLead(UIElement e, bool value) => e.SetValue(LeadProperty, value);
    public static bool GetLead(UIElement e) => (bool)e.GetValue(LeadProperty);

    FrameworkElement? _lead;

    protected override Size MeasureOverride(Size available)
    {
        var width = 0.0;
        foreach (FrameworkElement e in InternalChildren)
        {
            e.Measure(new Size(Math.Max(0, available.Width - width), available.Height));
            width += e.DesiredSize.Width;
        }
        var showing = InternalChildren.OfType<FrameworkElement>().Where(e => e.Visibility != Visibility.Collapsed).ToArray();
        _lead = showing.FirstOrDefault(GetLead) ?? showing.FirstOrDefault(Ink.IsText);
        var height = showing.Where(e => _lead is null || e == _lead || e is Control).Select(e => e.DesiredSize.Height).DefaultIfEmpty().Max();
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size size)
    {
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleY;
        double? line = null;
        if (_lead is { } lead)
        {
            var x = InternalChildren.OfType<FrameworkElement>().TakeWhile(e => e != lead).Sum(e => e.DesiredSize.Width);
            var y = Middle(lead);
            Place(lead, x, y);
            // The row's own words without what a frame around it adds to them all (FramedBorder); those of a button as they show on it.
            if (Ink.IsText(lead)) line = y + lead.Margin.Top + Ink.Baseline(lead);
            else if (Ink.Line(lead).FirstOrDefault(Ink.IsText) is { } text) line = text.TransformToAncestor(this).Transform(new Point(0, Ink.Baseline(text))).Y;
        }
        var at = 0.0;
        foreach (FrameworkElement e in InternalChildren)
        {
            if (e != _lead) Place(e, at, line is { } b && Ink.IsText(e) ? Ink.Snap(b - Ink.Baseline(e), scale) - e.Margin.Top : Middle(e));
            at += e.DesiredSize.Width;
        }
        return size;

        double Middle(FrameworkElement e) => Ink.Snap((size.Height - e.DesiredSize.Height) / 2, scale);
        static void Place(FrameworkElement e, double x, double y) => e.Arrange(new Rect(x, y, e.DesiredSize.Width, e.DesiredSize.Height));
    }
}
