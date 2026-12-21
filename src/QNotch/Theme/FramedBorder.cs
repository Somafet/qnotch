using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QNotch.Core;

namespace QNotch.Theme;

/// <summary>How a framed element looks now.</summary>
public enum FrameFace { Rest, Hover, Pressed }

/// <summary>
/// An ordinary border that a picture theme can draw with a picture instead (spec/picture-themes.md, Frames). With any other style, or when the theme
/// has no picture for its <see cref="Slot"/>, it is a <see cref="Border"/> and nothing else. Templates give it the slot, and its face and mark in triggers.
/// </summary>
public sealed class FramedBorder : Border
{
    public static readonly DependencyProperty SlotProperty = Register(nameof(Slot), typeof(string), "");
    public static readonly DependencyProperty FaceProperty = Register(nameof(Face), typeof(FrameFace), FrameFace.Rest);
    public static readonly DependencyProperty MarkedProperty = Register(nameof(Marked), typeof(bool), false);
    /// <summary>The pictures of the style this element wears; null without any.</summary>
    static readonly DependencyProperty FramesProperty = Register("Frames", typeof(ThemeFrames), null);
    static readonly DependencyPropertyKey IsFramedKey = DependencyProperty.RegisterReadOnly(nameof(IsFramed), typeof(bool), typeof(FramedBorder), new(false));
    public static readonly DependencyProperty IsFramedProperty = IsFramedKey.DependencyProperty;

    static DependencyProperty Register(string name, Type type, object? value) =>
        DependencyProperty.Register(name, type, typeof(FramedBorder), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender, Reframe));

    static void Reframe(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (e.Property != SlotProperty && e.Property != FramesProperty) return;
        var border = (FramedBorder)d;
        border.ClearSlices();
        var framed = border.Art is not null;
        if (framed == border.IsFramed) return;
        d.SetValue(IsFramedKey, framed);
        // A corner can have four source pixels per DIP and shrink further on small controls.
        // Filter all nine pieces, leaving any scaling preference for the plain border intact.
        if (framed) border.SetCurrentValue(RenderOptions.BitmapScalingModeProperty, BitmapScalingMode.HighQuality);
        else border.InvalidateProperty(RenderOptions.BitmapScalingModeProperty);
    }

    public FramedBorder()
    {
        SetResourceReference(FramesProperty, ThemeManager.FramesKey);
        // A template may set its padding after the slot and the style are known.
        Loaded += (_, _) => ClearSlices();
    }

    /// <summary>In a version 4 entry a card's content stands at least the card frame's side slices from its sides (spec/picture-themes.md, Frames):
    /// the template's padding grows to that where it is less, and comes back with any other style.</summary>
    void ClearSlices()
    {
        if (Slot != "card") return;
        InvalidateProperty(PaddingProperty);
        if (GetValue(FramesProperty) is not ThemeFrames { Version: >= 4 } frames || frames.Find(Slot) is not { } art) return;
        var (pad, edge) = (Padding, BorderThickness);
        double left = Math.Max(pad.Left, art.Frame.Left - edge.Left), right = Math.Max(pad.Right, art.Frame.Right - edge.Right);
        if (left != pad.Left || right != pad.Right) SetCurrentValue(PaddingProperty, new Thickness(left, pad.Top, right, pad.Bottom));
    }

    /// <summary>Which picture: a key of <see cref="PictureTheme.Slots"/>.</summary>
    public string Slot { get => (string)GetValue(SlotProperty); set => SetValue(SlotProperty, value); }
    public FrameFace Face { get => (FrameFace)GetValue(FaceProperty); set => SetValue(FaceProperty, value); }
    /// <summary>It has the keyboard or is being moved: outlined in the accent, also over a picture.</summary>
    public bool Marked { get => (bool)GetValue(MarkedProperty); set => SetValue(MarkedProperty, value); }

    /// <summary>A picture shows. For templates whose plain look is not a border, such as a round grip.</summary>
    public bool IsFramed => (bool)GetValue(IsFramedProperty);

    /// <summary>The picture it is drawn with now, if any.</summary>
    internal FrameArt? Art => (GetValue(FramesProperty) as ThemeFrames)?.Find(Slot);

    protected override void OnRender(DrawingContext dc)
    {
        if (Art is not { } art) { base.OnRender(dc); return; }
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // the pointer sees the element, not the picture
        art.Draw(dc, RenderSize, Face, VisualTreeHelper.GetDpi(this));
        if (!Marked || RenderSize.Width < 1 || RenderSize.Height < 1) return;
        var r = Math.Max(0, CornerRadius.TopLeft - 0.5);
        dc.DrawRoundedRectangle(null, new Pen(TryFindResource("AccentBrush") as Brush, 1), new Rect(0.5, 0.5, RenderSize.Width - 1, RenderSize.Height - 1), r, r);
    }
}

/// <summary>
/// An icon button that hangs over the side of a card's content, so that its glyph lines up with what is there. With a frame it does not
/// hang: the frame ends at that side (spec/picture-themes.md, Frames).
/// </summary>
public static class Overhang
{
    static readonly DependencyProperty MarginProperty = DependencyProperty.RegisterAttached("Margin", typeof(Thickness), typeof(Overhang), new(Apply));
    static readonly DependencyProperty FramesProperty = DependencyProperty.RegisterAttached("Frames", typeof(ThemeFrames), typeof(Overhang), new(Apply));

    /// <summary>Gives the button its margin, whose negative sides are how far it hangs over.</summary>
    public static void Set(Button button, Thickness margin)
    {
        button.SetValue(MarginProperty, margin);
        button.SetResourceReference(FramesProperty, ThemeManager.FramesKey);
    }

    static void Apply(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var margin = (Thickness)d.GetValue(MarginProperty);
        if ((d.GetValue(FramesProperty) as ThemeFrames)?.Find("control") is not null) (margin.Left, margin.Right) = (Math.Max(0, margin.Left), Math.Max(0, margin.Right));
        ((Button)d).Margin = margin;
    }
}

/// <summary>The frames of one picture theme, cut and ready to draw. Built once per change of style.</summary>
public sealed class ThemeFrames
{
    readonly Dictionary<string, FrameArt> _art = [];

    public ThemeFrames(PictureTheme theme)
    {
        Version = theme.Version;
        foreach (var (slot, frame) in theme.Frames) _art[slot] = new(slot, frame, theme.Pictures[frame.Picture].Image);
    }

    /// <summary>The entry's version: some rules about the content apply from 4 on.</summary>
    public int Version { get; }

    public FrameArt? Find(string slot) => _art.GetValueOrDefault(slot);
}

/// <summary>One frame: nine pieces of a picture. The corners keep their size, the rest fills what is between them.</summary>
public sealed class FrameArt
{
    readonly ThemeFrame _frame;
    readonly bool _thumb;
    readonly double _hover;
    readonly BitmapSource _picture;
    readonly Dictionary<FrameFace, BitmapSource?[]> _faces = [];

    /// <summary>The frame as the file gives it: picture, scale and slices in DIPs.</summary>
    internal ThemeFrame Frame => _frame;

    internal FrameArt(string slot, ThemeFrame frame, BitmapSource picture)
    {
        (_frame, _picture) = (frame, picture);
        _thumb = slot == "thumb";
        _hover = slot == "card" ? PictureTheme.CardHover : PictureTheme.Hover;
    }

    /// <summary>Draws the frame over <paramref name="size"/>. Every line between two pieces lies on a whole pixel, so no gap shows.
    /// What tilts cannot keep to pixels: it is drawn upright and turned as one picture (<see cref="ThemeManager.TiltedKey"/>).</summary>
    public void Draw(DrawingContext dc, Size size, FrameFace face, DpiScale dpi)
    {
        if (size.Width <= 0 || size.Height <= 0) return;
        var pieces = Pieces(face);
        if (_thumb)
        {
            double w = (double)_picture.PixelWidth / _frame.Scale, h = (double)_picture.PixelHeight / _frame.Scale;
            dc.DrawImage(pieces[4], new Rect(Snap((size.Width - w) / 2, dpi.DpiScaleX), Snap((size.Height - h) / 2, dpi.DpiScaleY), w, h));
            return;
        }
        // Slices that do not fit shrink together, so a corner keeps its shape.
        var fit = Math.Min(1, Math.Min(size.Width / Math.Max(1, _frame.Left + _frame.Right), size.Height / Math.Max(1, _frame.Top + _frame.Bottom)));
        var xs = Lines(size.Width, _frame.Left * fit, _frame.Right * fit, dpi.DpiScaleX);
        var ys = Lines(size.Height, _frame.Top * fit, _frame.Bottom * fit, dpi.DpiScaleY);
        for (var row = 0; row < 3; row++)
            for (var column = 0; column < 3; column++)
            {
                if (pieces[row * 3 + column] is not { } piece) continue;
                double w = xs[column + 1] - xs[column], h = ys[row + 1] - ys[row];
                if (w <= 0 || h <= 0) continue;
                var place = new Rect(xs[column], ys[row], w, h);
                var across = _frame.RepeatAcross && column == 1 ? Copies(w, (double)piece.PixelWidth / _frame.Scale) : 1;
                var down = _frame.RepeatDown && row == 1 ? Copies(h, (double)piece.PixelHeight / _frame.Scale) : 1;
                if (across * down == 1) { dc.DrawImage(piece, place); continue; }
                var tiles = new ImageBrush(piece) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(place.X, place.Y, w / across, h / down), Stretch = Stretch.Fill };
                RenderOptions.SetBitmapScalingMode(tiles, BitmapScalingMode.HighQuality);
                tiles.Freeze();
                dc.DrawRectangle(tiles, null, place);
            }
    }

    /// <summary>How many whole copies fill a length: at least one.</summary>
    internal static int Copies(double length, double own) => Math.Max(1, (int)Math.Round(length / own, MidpointRounding.AwayFromZero));

    /// <summary>Where the pieces begin and end along one side.</summary>
    static double[] Lines(double length, double before, double after, double scale) =>
        [0, Snap(before, scale), Math.Max(Snap(before, scale), Snap(length - after, scale)), length];

    static double Snap(double v, double scale) => Math.Round(v * scale, MidpointRounding.AwayFromZero) / scale;

    /// <summary>The nine pieces of a face, by row; an empty one is null. A thumb has only the middle one.</summary>
    BitmapSource?[] Pieces(FrameFace face)
    {
        if (_faces.TryGetValue(face, out var known)) return known;
        var picture = face switch { FrameFace.Hover => Mixed(_picture, 255, _hover), FrameFace.Pressed => Mixed(_picture, 0, PictureTheme.Press), _ => _picture };
        int[] xs = [0, _frame.Left * _frame.Scale, _picture.PixelWidth - _frame.Right * _frame.Scale, _picture.PixelWidth];
        int[] ys = [0, _frame.Top * _frame.Scale, _picture.PixelHeight - _frame.Bottom * _frame.Scale, _picture.PixelHeight];
        var pieces = new BitmapSource?[9];
        for (var row = 0; row < 3; row++)
            for (var column = 0; column < 3; column++)
            {
                var cut = new Int32Rect(xs[column], ys[row], xs[column + 1] - xs[column], ys[row + 1] - ys[row]);
                if (cut.Width > 0 && cut.Height > 0) pieces[row * 3 + column] = Cut(picture, cut);
            }
        return _faces[face] = pieces;
    }

    static BitmapSource Cut(BitmapSource picture, Int32Rect cut)
    {
        var pixels = new byte[cut.Width * cut.Height * 4];
        picture.CopyPixels(cut, pixels, cut.Width * 4, 0);
        return Frozen(pixels, cut.Width, cut.Height);
    }

    /// <summary>Every pixel mixed toward white (255) or black (0), its transparency kept.</summary>
    static BitmapSource Mixed(BitmapSource picture, byte to, double t)
    {
        int w = picture.PixelWidth, h = picture.PixelHeight;
        var pixels = new byte[w * h * 4];
        picture.CopyPixels(pixels, w * 4, 0);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var target = to == 0 ? 0 : pixels[i + 3]; // premultiplied white
            for (var c = i; c < i + 3; c++) pixels[c] = (byte)Math.Round(pixels[c] + (target - pixels[c]) * t, MidpointRounding.AwayFromZero);
        }
        return Frozen(pixels, w, h);
    }

    static BitmapSource Frozen(byte[] pixels, int w, int h)
    {
        var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, w * 4);
        image.Freeze();
        return image;
    }
}
