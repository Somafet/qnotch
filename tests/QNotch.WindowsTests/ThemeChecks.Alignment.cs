using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using QNotch.Core;
using QNotch.Modules.Github;
using QNotch.Modules.Media;
using QNotch.Modules.Stats;
using QNotch.Modules.Weather;
using QNotch.Theme;
using MediaState = QNotch.Modules.Media.MediaState;

internal static partial class ThemeChecks
{
    // Where words and icons are drawn, against the picture under them and against each other (spec/ui-conventions.md, Alignment). It reads the
    // drawn glyphs, not the layout, at three scales: rounding to whole pixels goes wrong differently at each.
    static void Alignment()
    {
        var even = ThemeCollection.Load(Fixture("pictures/valid/round.qnotchpack"), out _)!.Themes.Single();
        // The same pictures with a lower edge that is 4 units taller, as on a raised key: its face is 2 above the middle of the picture.
        var pack = JsonNode.Parse(File.ReadAllText(Fixture("pictures/valid/round.qnotchpack")))!;
        foreach (var (slot, slice) in new[] { ("accent", 28), ("control", 16) }) pack["themes"]![0]!["frames"]![slot]!["slice"] = new JsonArray(slice, slice - 4, slice, slice);
        var raised = ThemeCollection.Read(System.Text.Encoding.UTF8.GetBytes(pack.ToJsonString()), out _)!.Themes.Single();
        foreach (var scale in new[] { 1, 1.5, 2 })
        {
            foreach (var theme in new[] { even, raised }) FaceCentres(theme, theme == raised ? "a raised key" : "a frame", scale);
            foreach (var theme in new[] { null, even }) OneLine(theme, scale);
        }
    }

    /// <summary>Lays an element out at a display scale, in no window.</summary>
    static void AtScale(FrameworkElement element, ThemeFile? theme, double scale)
    {
        var root = new Grid { UseLayoutRounding = true };
        root.Resources[ThemeManager.FramesKey] = theme is null ? null : new ThemeFrames(theme.Pictures!); // the notch window has them otherwise
        root.Children.Add(element);
        TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
        System.Windows.Documents.Typography.SetNumeralAlignment(root, FontNumeralAlignment.Tabular);
        for (var pass = 0; pass < 2; pass++)
        {
            // The scale reaches only the visuals there are, so once the templates are built it is set, and all of it laid out anew.
            VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
            foreach (var e in Descendants(root).OfType<UIElement>()) { e.InvalidateMeasure(); e.InvalidateArrange(); e.InvalidateVisual(); }
            root.InvalidateMeasure();
            root.Measure(new Size(800, 400));
            root.Arrange(new Rect(0, 0, 800, 400));
            root.UpdateLayout();
        }
        Require(Descendants(element).All(e => VisualTreeHelper.GetDpi(e).DpiScaleY == scale), $"the check did not lay out at {scale}x");
    }

    static string Words(DependencyObject o) => o switch { TextBlock t => t.Text, CachedText c => c.Content, _ => "" };
    static bool IsIcon(string s) => s[0] is >= '\uE000' and <= '\uF8FF';

    /// <summary>The line drawn words stand on and the middle of their capitals, or an icon's middle, from the top of an element around them.</summary>
    static (double Line, double Middle) Drawn(FrameworkElement text, Visual around)
    {
        GlyphRun? run = null;
        void Find(Drawing d)
        {
            if (d is GlyphRunDrawing g) { if (run is null || g.GlyphRun.FontRenderingEmSize > run.FontRenderingEmSize) run = g.GlyphRun; }
            else if (d is DrawingGroup group) foreach (var c in group.Children) Find(c);
        }
        Find(VisualTreeHelper.GetDrawing(text));
        double Y(double y) => text.TransformToAncestor(around).Transform(new Point(0, y)).Y;
        var line = Y(run!.BaselineOrigin.Y);
        return (line, IsIcon(Words(text)) ? Y(text.ActualHeight / 2) : line - run.GlyphTypeface.CapsHeight * run.FontRenderingEmSize / 2);
    }

    static void FaceCentres(ThemeFile theme, string on, double scale)
    {
        object Style(string key) => Application.Current.FindResource(key);
        StackPanel Both(double size) => new()
        {
            Orientation = Orientation.Horizontal,
            Children = { UiKit.Glyph(Glyphs.Refresh, size), new TextBlock { Text = "Hold", Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center } },
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        foreach (var size in new[] { 30, 28, 24 }) row.Children.Add(new Button { Style = (Style)Style("IconButton"), Content = Glyphs.Refresh, Width = size, Height = size });
        foreach (var on2 in new[] { false, true }) row.Children.Add(new ToggleButton { Style = (Style)Style("IconToggle"), Content = Glyphs.Refresh, IsChecked = on2 });
        foreach (var size in new[] { 11.0, 12, 13 })
        {
            row.Children.Add(new Button { Content = "Hold", FontSize = size, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new Button { Content = "Hold", FontSize = size, Style = (Style)Style("AccentButton"), Padding = new Thickness(10, 4, 10, 4), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new Button { Content = Both(size), FontSize = size, Padding = new Thickness(6, 2, 6, 2), VerticalAlignment = VerticalAlignment.Center });
        }
        // The row's items keep one line, on the face the selected one has.
        foreach (var on2 in new[] { false, true }) row.Children.Add(new RadioButton { Content = "25", Style = (Style)Style("SegmentButton"), IsChecked = on2, VerticalAlignment = VerticalAlignment.Center });
        var media = new MediaCard(new MediaState(new MediaModule()) { HasSession = true, CanPlayPause = true }, null!) { Width = 430, Height = 100 };
        AtScale(new StackPanel { Children = { row, media } }, theme, scale);

        var seen = 0;
        foreach (var control in Descendants(row).Concat(Descendants(media)).OfType<ButtonBase>().Where(b => b.Visibility == Visibility.Visible))
        {
            if (Descendants(control).OfType<FramedBorder>().FirstOrDefault() is not { } border || (!border.IsFramed && control is not RadioButton)) continue;
            var frame = theme.Pictures!.Frames[control is RadioButton || border.Slot == "accent" ? "accent" : "control"];
            var fit = Math.Min(1, Math.Min(border.ActualWidth / (frame.Left + frame.Right), border.ActualHeight / (frame.Top + frame.Bottom)));
            var face = border.ActualHeight / 2 + (frame.Top - frame.Bottom) / 2.0 * fit;
            foreach (var text in Descendants(border).OfType<FrameworkElement>().Where(e => Words(e).Length > 0))
            {
                var off = Drawn(text, border).Middle - face;
                // The nearest whole pixel, no matter how the control's height divides.
                Require(Math.Abs(off) * scale <= 0.55, $"on {on} at {scale}x, {(IsIcon(Words(text)) ? "an icon" : $"\"{Words(text)}\"")} of size {text.GetValue(TextBlock.FontSizeProperty)} on {control.GetType().Name} {control.ActualWidth:0}x{control.ActualHeight:0} is drawn {off:+0.00;-0.00} from the middle of the face");
                seen++;
            }
        }
        Require(seen == 22, $"expected 22 words and icons on frames, saw {seen}");
    }

    static void OneLine(ThemeFile? theme, double scale)
    {
        var style = theme is null ? "without a frame" : "with frames";
        // The pill: the numbers, the weather and the clock on the line of a plain segment, each a pill segment high.
        var stats = new StatsState { CpuPercent = 41, GpuAvailable = false, Clock = "18:42" };
        var weather = new WeatherState { Status = WeatherStatus.Ready, PillVisible = true, TempText = "14°" };
        var plain = new TextBlock { Text = "Song", VerticalAlignment = VerticalAlignment.Center };
        var pill = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Height = 22, Children = { plain, StatsSegments.Pill(stats, _ => { }), WeatherSegments.Pill(weather) } };
        System.Windows.Documents.TextElement.SetFontSize(pill, 12);
        AtScale(pill, theme, scale);
        Stand("the pill", pill, plain);

        var github = new GithubCard(new GithubState { GithubStatus = GithubStatus.Ready, GithubTotalText = "1,573 contributions", GithubStreakText = "43 day streak" }, null!, null!) { Width = 430, Height = 110 };
        AtScale(github, theme, scale);
        Stand("the GitHub card", github, "1,573 contributions", "43 day streak");
        var timer = Card("timer", new QNotch.Modules.Pomodoro.PomodoroModule());
        (timer.Width, timer.Height) = (194, 100);
        AtScale(timer, theme, scale);
        Stand("the timer", timer, "18:42", L.T("timer.paused"));

        void Stand(string where, FrameworkElement root, params object[] on)
        {
            var texts = Descendants(root).OfType<FrameworkElement>().Where(e => Words(e) is { Length: > 0 } w && !IsIcon(w) && e.Visibility == Visibility.Visible && VisualTreeHelper.GetDrawing(e) is not null).ToArray();
            if (on is not [FrameworkElement]) texts = [.. on.Cast<string>().Select(s => texts.Single(t => Words(t) == s))];
            Require(texts.Length >= 2, $"{where}: missing words");
            var line = Drawn(texts[0], root).Line;
            foreach (var t in texts)
            {
                var off = Drawn(t, root).Line - line;
                Require(Math.Abs(off) * scale <= 0.55, $"in {where} {style} at {scale}x, \"{Words(t)}\" stands {off:+0.00;-0.00} off the line of \"{Words(texts[0])}\"");
            }
        }
    }
}
