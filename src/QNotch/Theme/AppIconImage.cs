using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QNotch.Core;

namespace QNotch.Theme;

/// <summary>
/// Another app's icon. Some are a plain white or black shape without a plate, made for the taskbar: Windows gives the one for its own light or dark
/// mode, which says nothing about what is behind it here. Such a shape is drawn in the text color where it would be as light or as dark as that
/// (spec/ui-conventions.md, Colors from elsewhere). Every other icon stays as it is.
/// </summary>
internal sealed class AppIconImage : Image
{
    internal enum Shape { Picture, White, Black }

    static readonly DependencyProperty TextProperty = DependencyProperty.Register("Text", typeof(Brush), typeof(AppIconImage), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    ImageSource? _seen;
    Shape _shape;

    public AppIconImage() => SetResourceReference(TextProperty, "TextPrimaryBrush");

    protected override void OnRender(DrawingContext dc)
    {
        if (Source is not BitmapSource icon || GetValue(TextProperty) is not SolidColorBrush text) { base.OnRender(dc); return; }
        if (!ReferenceEquals(_seen, icon)) (_seen, _shape) = (icon, Of(icon));
        // The text stands out from what is behind it, so a shape on the other side of the middle does not.
        var textIsLight = Contrast.Ratio(Colors.Black, text.Color) >= Contrast.Ratio(Colors.White, text.Color);
        if (_shape == Shape.Picture || _shape == Shape.White == textIsLight) { base.OnRender(dc); return; }
        var mask = new ImageBrush(icon) { Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(mask, BitmapScalingMode.HighQuality);
        mask.Freeze();
        dc.PushOpacityMask(mask);
        dc.DrawRectangle(text, null, new Rect(RenderSize));
        dc.Pop();
    }

    /// <summary>White or black when every solid pixel is nearly that and a good part of the square is clear. A plate fills the square, and what stands on it differs from it.</summary>
    internal static Shape Of(BitmapSource icon)
    {
        var pixels = icon.Format == PixelFormats.Bgra32 ? icon : new FormatConvertedBitmap(icon, PixelFormats.Bgra32, null, 0);
        int w = pixels.PixelWidth, h = pixels.PixelHeight, clear = 0, solid = 0, white = 0, black = 0;
        var bgra = new byte[w * h * 4];
        pixels.CopyPixels(bgra, w * 4, 0);
        for (var i = 0; i < bgra.Length; i += 4)
        {
            if (bgra[i + 3] < 16) clear++;
            if (bgra[i + 3] < 250) continue; // a soft edge can be darkened by its own transparency
            solid++;
            int low = Math.Min(bgra[i], Math.Min(bgra[i + 1], bgra[i + 2])), high = Math.Max(bgra[i], Math.Max(bgra[i + 1], bgra[i + 2]));
            if (low >= 215) white++;
            else if (high <= 40) black++;
        }
        if (solid == 0 || clear < w * h / 4) return Shape.Picture;
        return white == solid ? Shape.White : black == solid ? Shape.Black : Shape.Picture;
    }
}
