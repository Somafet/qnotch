using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QNotch.Core;
using QNotch.Modules.Terminal;
using QNotch.Theme;
using QNotch.Theme.Liquid;

/// <summary>Colors the app does not choose, drawn on its own cards (spec/ui-conventions.md, Colors from elsewhere). Runs on the STA thread of an app with the styles loaded.</summary>
internal static class ForeignColorChecks
{
    const int Columns = 40, Rows = 5;
    static readonly Color White = Colors.White, Black = Colors.Black, Red = Color.FromRgb(0xD0, 0x30, 0x40), Blue = Color.FromRgb(0x20, 0x50, 0xE0);

    public static void Run()
    {
        // The card, the text and, where there is one, the opaque card behind a clear look.
        var light = Theme("Light");
        var dark = Theme("Dark");
        var tinted = new ResourceDictionary { ["CardBrush"] = new SolidColorBrush(Color.FromRgb(0xFF, 0xE3, 0xC4)), ["TextPrimaryBrush"] = new SolidColorBrush(Color.FromRgb(0x3A, 0x12, 0x3C)) };
        foreach (var (name, look) in new[] { ("the light theme", light), ("light glass", LiquidPalette.OnLight), ("a tinted light theme", tinted) }) OnLight(name, look);
        foreach (var (name, look) in new[] { ("the dark theme", dark), ("dark glass", LiquidPalette.OnDark) }) OnDark(name, look);
        Shapes();
        Icons(light, dark);
    }

    static ResourceDictionary Theme(string name) => new() { Source = new Uri($"pack://application:,,,/QNotch;component/Theme/Theme.{name}.xaml") };

    /// <summary>Every color a program can pick as text on the app's own card, and the app's own text on every background a program can pick.</summary>
    static void OnLight(string name, ResourceDictionary look)
    {
        var card = Card(look);
        for (var i = 0; i < 256; i++)
        {
            Readable($"{name}: color {i} as text", Cell(look, $"\u001b[38;5;{i}m█"), card);
            // Inverse swaps the two: the color is the background now, and the app's card is the text.
            Readable($"{name}: color {i} inverted", Cell(look, $"\u001b[7;38;5;{i}m█"), Rgb(i));
            Readable($"{name}: the app's text on color {i}", Cell(look, $"\u001b[48;5;{i}m█"), Rgb(i));
        }
        foreach (var c in new[] { "255;255;255", "255;240;0", "0;255;170" }) Readable($"{name}: true color {c}", Cell(look, $"\u001b[38;2;{c}m█"), card);
        // What can be read already is not touched, and a pair a program chose itself is a picture or hidden text as often as words.
        Same($"{name}: a dark color", Cell(look, "\u001b[38;2;90;10;60m█"), Color.FromRgb(90, 10, 60));
        Same($"{name}: a pair of the program's own", Cell(look, "\u001b[38;2;255;240;0;48;2;255;255;255m█"), Color.FromRgb(255, 240, 0));
        Same($"{name}: the background of its own", Cell(look, "\u001b[48;2;255;240;0m "), Color.FromRgb(255, 240, 0));
    }

    /// <summary>On a dark card programs keep the colors they chose for one.</summary>
    static void OnDark(string name, ResourceDictionary look)
    {
        for (var i = 0; i < 256; i++) Same($"{name}: color {i} as text", Cell(look, $"\u001b[38;5;{i}m█"), Rgb(i));
        Same($"{name}: true color", Cell(look, "\u001b[38;2;1;2;3m█"), Color.FromRgb(1, 2, 3));
    }

    static void Shapes()
    {
        Is(AppIconImage.Shape.White, Glyph(White), "a white shape");
        Is(AppIconImage.Shape.White, Glyph(Color.FromRgb(0xE6, 0xE6, 0xE6)), "an off-white shape");
        Is(AppIconImage.Shape.Black, Glyph(Black), "a black shape");
        Is(AppIconImage.Shape.Picture, Glyph(Red), "a shape in a color");
        Is(AppIconImage.Shape.Picture, Glyph(White, plate: Black), "a white shape on a black plate");
        Is(AppIconImage.Shape.Picture, Glyph(Black, plate: White), "a black shape on a white plate");
        Is(AppIconImage.Shape.Picture, Glyph(White, plate: White), "a plain white plate");
        Is(AppIconImage.Shape.Picture, Glyph(White, dot: Blue), "a white shape with a blue part");
        static void Is(AppIconImage.Shape want, BitmapSource icon, string what) { var got = AppIconImage.Of(icon); Require(got == want, $"{what} counts as {got}"); }
    }

    static void Icons(ResourceDictionary light, ResourceDictionary dark)
    {
        var (lightInk, darkInk) = (Ink(light), Ink(dark));
        var icon = new AppIconImage { Source = Glyph(White), Width = 24, Height = 24 };
        var host = new Border { Child = icon, Resources = dark };
        Same("a white shape on dark", Middle(host), White);
        host.Resources = light; // the same tile, after a switch
        Same("a white shape on light", Middle(host), lightInk);
        Require(Draw(host)[0].A == 0, "the clear part of a redrawn shape is painted");
        host.Resources = dark;
        Same("a white shape back on dark", Middle(host), White);
        icon.Source = Glyph(Black);
        Same("a black shape on dark", Middle(host), darkInk);
        host.Resources = light;
        Same("a black shape on light", Middle(host), Black);
        foreach (var (source, color) in new[] { (Glyph(Red), Red), (Glyph(White, plate: Blue), White) })
        {
            icon.Source = source;
            foreach (var look in new[] { light, dark }) { host.Resources = look; Same("an icon with a color or a plate of its own", Middle(host), color); }
        }
        icon.Source = null;
        Require(Draw(host).All(c => c.A == 0), "no icon draws nothing");
    }

    /// <summary>A tall bar in the middle of a 48 px square, as clear around it as an icon without a plate is.</summary>
    static BitmapSource Glyph(Color shape, Color? plate = null, Color? dot = null)
    {
        const int size = 48;
        var bgra = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var c = x is >= 14 and < 34 && y is >= 6 and < 42 ? y < 12 && dot is { } d ? d : shape : plate ?? Colors.Transparent;
                var i = (y * size + x) * 4;
                (bgra[i], bgra[i + 1], bgra[i + 2], bgra[i + 3]) = c.A == 0 ? ((byte)0, (byte)0, (byte)0, (byte)0) : (c.B, c.G, c.R, (byte)255);
            }
        var icon = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, bgra, size * 4);
        icon.Freeze();
        return icon;
    }

    static Color Middle(FrameworkElement host) => Draw(host)[12 * 24 + 12];

    static Color[] Draw(FrameworkElement host)
    {
        host.Measure(new Size(24, 24)); host.Arrange(new Rect(0, 0, 24, 24)); host.UpdateLayout();
        return Pixels(host, 24, 24);
    }

    /// <summary>The middle of the first cell after a program wrote <paramref name="output"/>. A full block fills its cell, so that is the color of the text itself.</summary>
    static Color Cell(ResourceDictionary look, string output)
    {
        var stage = _stage ??= new Stage();
        stage.Buffer.Feed("\u001bc" + output);
        stage.Host.Resources = look;
        stage.Surface.InvalidateVisual();
        stage.Host.Measure(new Size(60, 40)); stage.Host.Arrange(new Rect(0, 0, 60, 40)); stage.Host.UpdateLayout();
        // The first cell starts at the card's text inset, 8 from the top, and is 7.2 by 17.
        return Pixels(stage.Host, 60, 40)[16 * 60 + (int)(PanelMetrics.TextInset - PanelMetrics.Gap - 1 + 3.6)];
    }

    static Stage? _stage;
    sealed class Stage
    {
        public readonly TerminalBuffer Buffer = new(Columns, Rows);
        public readonly TerminalSurface Surface;
        public readonly Border Host;
        public Stage() => Host = new Border { Child = Surface = new TerminalSurface(Buffer, _ => { }, (_, _) => { }, () => { }, _ => { }) };
    }

    static Color[] Pixels(Visual visual, int w, int h)
    {
        var picture = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        picture.Render(visual);
        var bgra = new byte[w * h * 4];
        new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0).CopyPixels(bgra, w * 4, 0);
        return [.. Enumerable.Range(0, w * h).Select(i => Color.FromArgb(bgra[i * 4 + 3], bgra[i * 4 + 2], bgra[i * 4 + 1], bgra[i * 4]))];
    }

    static Color Card(ResourceDictionary look) => ((SolidColorBrush)(look[LiquidPalette.SolidCardKey] ?? look["CardBrush"])).Color;
    static Color Ink(ResourceDictionary look) => ((SolidColorBrush)look["TextPrimaryBrush"]).Color;
    /// <summary>What the buffer makes of an indexed color, so the check follows the palette.</summary>
    static Color Rgb(int index)
    {
        var buffer = new TerminalBuffer(Columns, Rows);
        buffer.Feed($"\u001b[38;5;{index}mx");
        var rgb = buffer.Capture().Lines[0][0].Foreground;
        return Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }

    static void Readable(string what, Color text, Color behind) => Require(text.A == 255 && Contrast.Ratio(text, behind) >= Contrast.Text, $"{what}: {text} on {behind} has {Contrast.Ratio(text, behind):0.00}:1");
    static void Same(string what, Color got, Color want) => Require(got.A == 255 && Math.Abs(got.R - want.R) <= 2 && Math.Abs(got.G - want.G) <= 2 && Math.Abs(got.B - want.B) <= 2, $"{what} is {got}, not {want}");
    static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
}
