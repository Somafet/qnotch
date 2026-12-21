using System.Windows;
using System.Windows.Controls;
using QNotch.Theme;

namespace QNotch.Modules.Ai;

/// <summary>
/// Thin progress bar that turns warning / danger colored as usage climbs. A picture theme draws it with its bar frames, but the done part
/// keeps such a color, because it says something (spec/picture-themes.md, Frames).
/// </summary>
public sealed class UsageBar : Panel
{
    public static readonly DependencyProperty PercentProperty = DependencyProperty.Register(nameof(Percent), typeof(double), typeof(UsageBar),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsArrange, (d, _) => ((UsageBar)d).Paint()));

    readonly FramedBorder _track = new() { Slot = "track", CornerRadius = new(2.5) }, _done = new() { CornerRadius = new(2.5) };

    public UsageBar()
    {
        Height = 5;
        _track.SetResourceReference(Border.BackgroundProperty, "ControlHoverBrush");
        Children.Add(_track);
        Children.Add(_done);
        Paint();
    }

    public double Percent { get => (double)GetValue(PercentProperty); set => SetValue(PercentProperty, value); }

    void Paint()
    {
        var brush = Percent >= 90 ? "DangerBrush" : Percent >= 75 ? "WarningBrush" : "AccentBrush";
        _done.Slot = brush == "AccentBrush" ? "fill" : "";
        _done.SetResourceReference(Border.BackgroundProperty, brush);
    }

    protected override Size MeasureOverride(Size available)
    {
        foreach (UIElement part in Children) part.Measure(available);
        return default;
    }

    protected override Size ArrangeOverride(Size size)
    {
        _track.Arrange(new Rect(size));
        var done = Math.Clamp(Percent, 0, 100);
        _done.Arrange(new Rect(0, 0, done <= 0 ? 0 : Math.Min(size.Width, Math.Max(size.Height, size.Width * done / 100)), size.Height));
        return size;
    }
}
