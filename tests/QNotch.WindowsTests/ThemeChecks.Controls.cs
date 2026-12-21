using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QNotch.Core;
using QNotch.Modules;
using QNotch.Modules.Github;
using QNotch.Modules.Media;
using QNotch.Modules.Weather;
using QNotch.Shell;
using QNotch.Theme;
using MediaState = QNotch.Modules.Media.MediaState;

internal static partial class ThemeChecks
{
    // Use real cards. A control on its own cannot show clipping by the card's body.
    static void PictureControls(PictureStage stage)
    {
        var theme = ThemeCollection.Load(Fixture("pictures/valid/round.qnotchpack"), out _)!.Themes.Single();
        var root = (Grid)stage.Window.RootElement;
        var weather = new WeatherState { Status = WeatherStatus.NoPlace };
        var body = new WeatherCard(weather, new WeatherService(null!, weather, new()), stage.Shell);
        var host = new CardHost(new CardDescriptor("check", "Check", 1, () => body), stage.Cards) { Content = body, Width = 460, Height = 148 };
        root.Children.Add(host);
        Settle();
        var action = Descendants(body).OfType<Button>().Single(b => b.IsVisible);
        var original = action.RenderSize;
        stage.Wear(theme);
        var label = Descendants(action).OfType<ContentPresenter>().Single();
        var at = label.TransformToAncestor(action).Transform(new Point());
        var bottom = action.ActualHeight - at.Y - label.ActualHeight;
        // Centred on the whole face: the same space above and below the text (spec/picture-themes.md, Frames), give or take the pixel that layout rounding puts on one side.
        Require(at.X >= 14 && at.Y >= 6 && Math.Abs(bottom - at.Y) <= 1, $"the text action is not centred in its frame ({at.Y:0.#} above, {bottom:0.#} below)");

        void CheckIcons(string id, int expected)
        {
            Settle();
            var clip = Descendants(host).OfType<Border>().First(b => b.ClipToBounds);
            var icons = Descendants(host).OfType<Button>().Where(b => b.IsVisible).ToArray();
            Require(icons.Length == expected, $"{id}: missing controls");
            foreach (var icon in icons)
            {
                var frame = Descendants(icon).OfType<FramedBorder>().Single();
                var bounds = frame.TransformToAncestor(clip).TransformBounds(new Rect(frame.RenderSize));
                Require(frame.IsFramed && frame.RenderSize == icon.RenderSize && new Rect(clip.RenderSize).Contains(bounds),
                    $"{id}: incomplete button frame");
                var glyph = Descendants(icon).OfType<TextBlock>().Single();
                var top = glyph.TransformToAncestor(icon).Transform(new Point()).Y;
                Require(top >= 2 && icon.ActualHeight - top - glyph.ActualHeight >= top + 0.5, $"{id}: glyph sits on the lower bevel");
            }
        }

        weather.Status = WeatherStatus.Ready;
        CheckIcons("weather link", 1);
        weather.Status = WeatherStatus.NoPlace;
        stage.Wear(null);
        Require(action.RenderSize == original, "the action retained the frame's padding");
        host.Content = new GithubCard(new GithubState { GithubStatus = GithubStatus.Ready }, null!, stage.Shell);
        stage.Wear(theme);
        CheckIcons("refresh", 1);
        host.Content = new MediaCard(new MediaState(new MediaModule()) { HasSession = true, CanPlayPause = true }, stage.Shell);
        CheckIcons("play and disabled transport", 3);
        root.Children.Remove(host);
        stage.Wear(null);

        // Shrink the fixture's 57-pixel circle to a small button. At both scales,
        // require at least two partially covered pixels per pixel of diameter.
        var edge = new FramedBorder { Slot = "accent", Width = 24, Height = 24 };
        RenderOptions.SetBitmapScalingMode(edge, BitmapScalingMode.NearestNeighbor);
        edge.Resources[ThemeManager.FramesKey] = new ThemeFrames(theme.Pictures!);
        edge.Measure(new Size(24, 24));
        edge.Arrange(new Rect(0, 0, 24, 24));
        edge.UpdateLayout();
        foreach (var scale in new[] { 1, 2 })
        {
            var n = scale * 24;
            var target = new RenderTargetBitmap(n, n, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            target.Render(edge);
            var samples = new byte[n * n * 4];
            target.CopyPixels(samples, n * 4, 0);
            var partial = Enumerable.Range(0, n * n).Count(i => samples[4 * i + 3] is > 0 and < 255);
            Require(partial >= 2 * n && Pixel(target, 0, 0).A == 0 && Pixel(target, n / 2, n / 2).A == 255, $"frame edge aliased at {scale}x");
        }
        edge.Resources.Remove(ThemeManager.FramesKey);
        Require(!edge.IsFramed && RenderOptions.GetBitmapScalingMode(edge) == BitmapScalingMode.NearestNeighbor, "framing changed the plain border's scaling");
    }

    // A part only in the open panel: never on the pill, where it neither shows nor takes the pointer, and in the panel at its place there
    // without travelling, coming in over the last 30% of the opening.
    static void PanelOnly(PictureStage stage)
    {
        var (w, shell) = (stage.Window, stage.Shell);
        stage.WearPart(p => p with { OnPill = false });
        var pill = stage.Surface;
        Require(stage.Parts.At(0).Opacity == 0, "a part only in the panel shows on the pill");
        // The example part hangs 12 below the pill; there it would take the pointer like the pill.
        Require(w.RootElement.InputHitTest(new Point(pill.Right - 60 + 22, pill.Top + 46)) != stage.Parts, "a part only in the panel takes the pointer under the pill");
        shell.SelectTab("home");
        shell.OpenPanel();
        Settle();
        Settle();
        var at = stage.Parts.At(0);
        Require(at.Opacity == 1 && Math.Abs(at.Place.X - (stage.Surface.Right - 180)) < 0.6, $"a part only in the panel is not at its place there: {at.Place}, {at.Opacity}");
        var spot = new Point?[] { new Point(-180, 40) };
        foreach (var (open, want) in new[] { (0.5, 0.0), (0.7, 0.0), (0.85, 0.5), (1.0, 1.0) })
        {
            stage.Parts.Place(new Rect(0, 0, 720, 300), open, 1, spot);
            Require(Math.Abs(stage.Parts.At(0).Opacity - want) < 0.01 && Math.Abs(stage.Parts.At(0).Place.X - 540) < 0.6,
                $"at {open} open the part shows {stage.Parts.At(0).Opacity} at {stage.Parts.At(0).Place.X}, not {want} at its place");
        }
        shell.ClosePanel();
        Settle();
        Require(stage.Parts.At(0).Opacity == 0, "a part only in the panel stays on the pill after closing");
        stage.Wear(stage.Theme);
    }

    // A version 4 card keeps its content at least the frame's side slices in; version 3 and plain cards keep the usual inset.
    static void CardSlices(PictureStage stage)
    {
        var themes = ThemeCollection.Load(Fixture("pictures/valid/wide-card.qnotchpack"), out _)!.Themes;
        var root = (Grid)stage.Window.RootElement;
        var weather = new WeatherState { Status = WeatherStatus.NoPlace };
        var body = new WeatherCard(weather, new WeatherService(null!, weather, new()), stage.Shell);
        var host = new CardHost(new CardDescriptor("check", "Check", 1, () => body), stage.Cards) { Content = body, Width = 460, Height = 148 };
        root.Children.Add(host);
        (double Left, double Right) Inset()
        {
            Settle();
            var b = body.TransformToAncestor(host).TransformBounds(new Rect(body.RenderSize));
            var title = Descendants(host).OfType<TextBlock>().First(t => t.Name == "TitleText").TransformToAncestor(host).Transform(new Point());
            return (Math.Round(Math.Min(b.Left, title.X), 1), Math.Round(host.ActualWidth - b.Right, 1));
        }
        var plain = Inset();
        stage.Wear(themes[0]);
        var wide = Inset();
        Require(wide.Left >= 28 && wide.Right >= 24, $"version 4 card content {wide.Left} and {wide.Right} from the sides, within the frame's slices of 28 and 24");
        stage.Wear(themes[1]);
        Require(Inset() == plain, $"a version 3 card moved its content: {Inset()} instead of {plain}");
        stage.Wear(null);
        Require(Inset() == plain, "the content stayed in after the style changed");
        root.Children.Remove(host);
    }
}
