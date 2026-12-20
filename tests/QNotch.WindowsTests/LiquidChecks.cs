using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using QNotch.Core;
using QNotch.Interop;
using QNotch.Shell;
using QNotch.Shell.Settings;
using QNotch.Theme;
using QNotch.Theme.Liquid;
using Windows.Security.Authorization.AppCapabilityAccess;

/// <summary>
/// Liquid glass (spec/themes.md, Liquid glass (Windows), Checks). Nothing here captures the screen or shows a window: the shader draws made-up backgrounds into
/// textures, and where the running glass is checked, a made-up display stands in for the capture.
/// </summary>
internal static partial class LiquidChecks
{
    static readonly LiquidLook Look = LiquidLook.Standard;

    /// <summary>Only these checks.</summary>
    public static int Alone(bool software)
    {
        Rules();
        Console.WriteLine("PASS the numbers, the words and what the code can do");
        LiquidEvidence.OnThread(() =>
        {
            LiquidGlass.Software = software;
            Window();
            LiquidStyleChecks.Run();
            Console.WriteLine("PASS the notch window, its fallbacks and the exclusion from capture");
            Turns();
            News();
            Console.WriteLine("PASS a picture is compared and drawn only when it can matter, the newest one always counts, and a quiet display is taken less often");
            Console.WriteLine("PASS no old picture, late report or late capture after a pause, a display change or an ended capture");
            Pixels(software);
            Console.WriteLine($"PASS the shader's pixels{(software ? " (software renderer)" : "")}");
        });
        return 0;
    }

    /// <summary><c>--liquid-motion</c> starts the whole app, with whatever its data folder says. Only <c>--live</c> may leave the real capture in place, and that has
    /// to be settled before the app starts. Nothing starts here.</summary>
    static void MotionRuns()
    {
        var real = LiquidGlass.Open;
        try
        {
            void Case(string args, bool inside, bool starts, bool captures)
            {
                LiquidGlass.Open = real;
                var refusal = LiquidMotion.Prepare(["--liquid-motion", .. args.Split(' ', StringSplitOptions.RemoveEmptyEntries)], inside);
                Require(refusal is null == starts, $"--liquid-motion {args}: {refusal ?? "starts"}");
                Require(LiquidGlass.Open == real == captures, $"--liquid-motion {args}: the real capture is {(captures ? "gone" : "still there")}");
                if (captures) return;
                var shut = false;
                try { LiquidGlass.Open(null!, default!, [], () => { }, default); } catch (InvalidOperationException) { shut = true; }
                Require(shut, $"--liquid-motion {args}: something opens in place of the capture");
            }
            foreach (var inside in new[] { false, true })
            {
                // On the real display: with its own data folder and --live, or not at all.
                Case("--debug-control --data-dir C:/motion --live", inside, starts: true, captures: true);
                foreach (var args in new[] { "--debug-control --data-dir C:/motion", "--debug-control --data-dir C:/motion --plain", "--debug-control --data-dir C:/motion --live --plain",
                    "--debug-control --data-dir C:/motion --video", "--debug-control --live", "--debug-control --data-dir --live", "--debug-control --live --data-dir", "--live", "--live --data-dir C:/motion",
                    "--debug-control --data-dir C:/motion --live --snapshot C:/out", "--debug-control --data-dir C:/motion --live --style default", "--debug-control --data-dir C:/motion --live --software" })
                    Case(args, inside, starts: false, captures: false);
                // A normal style is measured as it comes with the app: no imported file, no missing or odd name.
                foreach (var args in new[] { "--style", "--style custom", "--style pack-1", "--style Frost", "--style --times 3", "--style liquid-glass", "--live --style default" })
                    Case(args + (inside ? " --measure C:/out --data-dir C:/out/data" : ""), inside, starts: false, captures: false);
            }
            // The made-up display: always without the capture, and only as the app's isolated measuring run.
            Case("--plain --style default", inside: false, starts: false, captures: false);
            foreach (var args in new[] { "", "--plain", "--video --times 3", "--software", "--style default", "--style frost --times 3", "--style midnight --software" })
            {
                Case(args, inside: false, starts: true, captures: false);
                Case(args + " --measure C:/out --data-dir C:/out/data", inside: true, starts: true, captures: false);
                Case(args, inside: true, starts: false, captures: false);
            }
            Case("--only --measure C:/out --data-dir C:/out/data", inside: true, starts: false, captures: false); // --only takes --measure: a normal app
        }
        finally { LiquidGlass.Open = real; }
    }

    /// <summary>The numbers: lens, shapes, readable colors, the setting and the words about it.</summary>
    public static void Rules()
    {
        MotionRuns();

        // The bend: none past the lens, none in air, more toward the outline, and the outline's own limit.
        Require(LiquidOptics.Bend(34, 34, 1.35) == 0 && LiquidOptics.Bend(50, 34, 1.35) == 0, "the flat middle bends");
        for (var d = 0.0; d < 34; d++) Require(LiquidOptics.Bend(d, 34, 1) < 1e-9 && LiquidOptics.Bend(d, 34, 1.35) > LiquidOptics.Bend(d + 1, 34, 1.35), $"the bend {d} DIPs inside");
        foreach (var reach in new[] { 10.0, 28, 60 }) Require(Math.Abs(LiquidOptics.Bend(0, 34, 1.35, LiquidOptics.Strength(reach, 1.35)) - reach) < 1e-3, $"the strength for a reach of {reach}");

        // Exactly the notch's own outline at every size, with the lens and the clear rim inside it.
        var panel = LiquidOptics.Shape(new Rect(20, 0, 720, 380), 26, open: true, 1, Look);
        Require(panel.Box is { Left: 20, Right: 740, Bottom: 380, Top: < -60 } && panel.Radius == 26 && panel.Depth == 34 && panel is { Ior: 1.35, Rim: 18, Bend: LiquidOptics.Reach }, $"the panel's glass: {panel}");
        var pill = LiquidOptics.Shape(new Rect(100, 0, 240, 38), 16, open: true, 1, Look);
        Require(pill.Box is { Left: 100, Right: 340, Bottom: 38 } && pill.Radius == 16 && pill.Bend is > 15 and < 30 && pill.Depth < 34 && pill.Rim <= 10.3, $"the pill's glass: {pill}");
        for (var h = (double)NotchWindow.TuckH; h <= NotchWindow.PanelH + 12; h += 1.7)
            foreach (var open in new[] { true, false })
                foreach (var s in new[] { 1.0, 1.5, 2.0 })
                {
                    var own = new Rect(31, 5, 300, h);
                    var glass = LiquidOptics.Shape(own, 9, open, s, Look);
                    Require(Math.Abs(glass.Box.Left - 31 * s) < 1e-6 && Math.Abs(glass.Box.Right - 331 * s) < 1e-6 && Math.Abs(glass.Box.Bottom - (5 + h) * s) < 1e-6 && Math.Abs(glass.Radius - 9 * s) < 1e-6 && (open || Math.Abs(glass.Box.Top - 5 * s) < 1e-6),
                        $"{h:0.0} high the glass is {glass.Box}, not the notch's {own}");
                    Require(LiquidOptics.Bend(0, glass.Depth / s, glass.Ior, glass.Bend / s) <= h * 0.62 + 1e-6 && glass.Depth <= Math.Max(0.5, h * 0.62) * s + 1e-6 && glass.Rim <= h * 0.27 * s + 1e-6, $"{h:0.0} high the glass looks past itself");
                }
        var twice = LiquidOptics.Shape(new Rect(20, 0, 720, 380), 26, open: true, 2, Look);
        Require(twice.Box == new Rect(panel.Box.X * 2, panel.Box.Y * 2, panel.Box.Width * 2, panel.Box.Height * 2) && twice.Depth == 68 && twice.Radius == 52 && twice.Ior == panel.Ior, "the glass at 200%");

        Readable();

        LiquidStyleChecks.Rules();
        Dirty();
        Private();
        Begin();
    }

    /// <summary>Where Windows says the display changed: what touches the glass, what it may look at, and every odd report counting as a change everywhere.</summary>
    static void Dirty()
    {
        var watched = new Area(100, 0, 400, 80);
        bool Touched(Action<DirtyAreas> report) { var d = new DirtyAreas(1000, 600); report(d); return d.Touches(watched); }
        Require(!Touched(d => d.Add(400, 0, 600, 600)) && !Touched(d => d.Add(0, 80, 1000, 520)) && !Touched(d => { d.Add(0, 0, 100, 600); d.Add(500, 10, 1, 1); }), "a change next to the glass touches it");
        Require(Touched(d => d.Add(399, 79, 1, 1)) && Touched(d => d.Add(0, 0, 1000, 600)) && Touched(d => { d.Add(500, 500, 10, 10); d.Add(100, 0, 1, 1); }), "a change behind the glass does not touch it");
        Require(Touched(_ => { }) && Touched(d => { d.Add(500, 500, 10, 10); d.Unknown(); }), "no report counts as no change");
        foreach (var (x, y, w, h) in new[] { (500, 500, 0, 10), (500, 500, 10, -1), (-1, 500, 10, 10), (500, 500, 501, 10), (1200, 500, 10, 10), (500, 600, 1, 1), (int.MaxValue, 1, int.MaxValue, 1) })
            Require(Touched(d => d.Add(x, y, w, h)), $"an area that is not on the display is believed: {x}, {y}, {w}, {h}");
        var again = new DirtyAreas(1000, 600);
        again.Unknown();
        again.Clear();
        again.Add(500, 500, 10, 10);
        Require(!again.Touches(watched), "the last picture's report counts for the next one");

        // Through the interface Windows gives them in.
        bool Reported(int count, Func<int, Windows.Graphics.RectInt32> area)
        {
            using var list = new ComPointer(WinRT.MarshalInterface<IReadOnlyList<Windows.Graphics.RectInt32>>.FromManaged([.. Enumerable.Range(0, count).Select(area)]));
            return Touched(d => d.Read(list));
        }
        Windows.Graphics.RectInt32 At(int x, int y, int w, int h) => new() { X = x, Y = y, Width = w, Height = h };
        Require(!Reported(3, i => At(500 + i, 90 + i, 20, 30)) && Reported(3, i => i == 2 ? At(399, 79, 5, 7) : At(500, 90, 20, 30)), "Windows' list of changed areas is read wrong");
        Require(!Reported(DirtyAreas.Most, _ => At(500, 90, 20, 30)) && Reported(DirtyAreas.Most + 1, _ => At(500, 90, 20, 30)) && Reported(0, _ => default), "a list that is empty or too long does not count as a change everywhere");

        // What the glass may show of the display: the blur's reach too, and the display's edge for everything past it.
        var pill = LiquidOptics.Shape(new Rect(260, 0, 240, 38), 16, open: true, 1, Look);
        var frame = new LiquidFrame(100, 0, 760, 430, 1, pill, null);
        Area region = frame.Region(), seen = frame.Watched(Look, 1000, 600);
        Require(seen == new Area(100 + region.Left - 12, 0, 100 + region.Right + 12, region.Bottom + 12), $"the glass looks at {seen}, drawn on {region}");
        var twice = frame with { Scale = 2 };
        Require(twice.Watched(Look, 1000, 600).Bottom == twice.Region().Bottom + 19, "the blur's reach does not follow the display's scale");
        Require((frame with { Left = -5000 }).Watched(Look, 1000, 600) is { Left: 0, Right: 1 } && (frame with { Left = 5000, Top = 5000 }).Watched(Look, 1000, 600) == new Area(999, 599, 1000, 600), "past the display's edge the glass does not look at the edge");
    }

    /// <summary>The steps before a capture starts, with stand-ins for all of them: none starts once nobody wants it, however late Windows gives its permission.</summary>
    static void Begin()
    {
        var started = 0;
        string Try(Task<AppCapabilityAccessStatus> access, bool leftOut, CancellationToken wanted, Action? prepare = null)
        {
            try { ScreenCapture.Begin(() => access, prepare ?? (() => { }), () => leftOut, () => started++, wanted); return "started"; }
            catch (LiquidUnavailableException ex) { return ex.Code; }
            catch (OperationCanceledException) { return "cancelled"; }
        }
        var allowed = Task.FromResult(AppCapabilityAccessStatus.Allowed);
        Require(Try(allowed, true, default) == "started" && started == 1, "a capture that may start does not");
        Require(Try(Task.FromResult(AppCapabilityAccessStatus.DeniedByUser), true, default) == "border" && Try(allowed, false, default) == "exclusion" && started == 1, "a capture starts with a border, or with the notch in it");

        using var late = new CancellationTokenSource();
        Require(Try(allowed, true, late.Token, late.Cancel) == "cancelled" && started == 1, "a capture starts although it was turned off during the last steps");

        var answer = new TaskCompletionSource<AppCapabilityAccessStatus>();
        using var off = new CancellationTokenSource();
        var waiting = Task.Run(() => Try(answer.Task, true, off.Token));
        Require(!waiting.Wait(100), "a capture does not wait for Windows' permission");
        off.Cancel();
        Require(waiting.Wait(5000) && waiting.Result == "cancelled", "turned off, the capture still waits for Windows' permission");
        answer.SetResult(AppCapabilityAccessStatus.Allowed);
        Require(started == 1, "a capture starts when Windows' permission comes too late");
    }

    /// <summary>Readable by construction, in both glasses: over every backdrop color, every text color keeps its contrast on each surface. So the text is readable
    /// whichever glass shows, also while the other would fit better.</summary>
    static void Readable()
    {
        static Vector3 Mix(Vector3 under, Color c) => Vector3.Lerp(under, LiquidStage.Rgb(c), c.A / 255f);
        foreach (var (glass, look, light) in new[] { ("dark", LiquidPalette.OnDark, false), ("light", LiquidPalette.OnLight, true) })
        {
            Color Of(string key)
            {
                var brush = (Brush)look[key];
                Require(brush is SolidColorBrush { IsFrozen: true, Opacity: 1 }, $"{glass}: {key} is not one frozen color");
                return ((SolidColorBrush)brush).Color;
            }
            // The body anywhere from its top to its bottom, over any color.
            List<Vector3> body = [];
            for (var r = 0; r <= 16; r++)
                for (var g = 0; g <= 16; g++)
                    for (var b = 0; b <= 16; b++)
                    {
                        var c = new Vector3(r, g, b) / 16;
                        if (light) body.AddRange([LiquidOptics.Lit(c, LiquidOptics.LightBlack) * LiquidOptics.LightTop, LiquidOptics.Lit(c, LiquidOptics.LightBlack) * LiquidOptics.LightBottom]);
                        else body.AddRange([LiquidOptics.Dark(c, LiquidOptics.DarkWhite, LiquidOptics.GlowTop) * LiquidOptics.DarkTop, LiquidOptics.Dark(c, LiquidOptics.DarkWhite, LiquidOptics.GlowBottom) * LiquidOptics.DarkBottom]);
                    }
            List<Vector3> On(List<Vector3> under, string key) => [.. under.Select(u => Mix(u, Of(key)))];
            double Ratio(string text, List<Vector3> under)
            {
                var own = LiquidOptics.Luminance(LiquidStage.Rgb(Of(text)));
                return under.Min(u => LiquidOptics.Luminance(u) is var l ? (Math.Max(own, l) + 0.05) / (Math.Min(own, l) + 0.05) : 0);
            }
            void Reads(string text, List<Vector3> under, string what)
            {
                var ratio = Ratio(text, under);
                Require(ratio >= 4.5, $"{glass}: {text} on {what} is {ratio:0.00}:1");
            }
            List<Vector3> card = On(body, "CardBrush"), hover = On(body, "CardHoverBrush");
            foreach (var (name, points) in new[] { ("the body", body), ("a card", card), ("a card under the pointer", hover) })
                foreach (var text in new[] { "TextPrimaryBrush", "TextSecondaryBrush", "TextTertiaryBrush", "AccentBrush", "DangerBrush", "SuccessBrush", "WarningBrush" })
                    Reads(text, points, name);
            foreach (var (control, text) in new[] { ("ControlBrush", "TextPrimaryBrush"), ("ControlBrush", "TextSecondaryBrush"), ("ControlBrush", "AccentBrush"), ("ControlHoverBrush", "TextPrimaryBrush"), ("ControlPressedBrush", "TextPrimaryBrush"), ("AccentSoftBrush", "TextPrimaryBrush"), ("AccentSoftBrush", "AccentBrush") })
                foreach (var (name, points) in new[] { ("the body", body), ("a card", card) })
                    Reads(text, On(points, control), $"{control} on {name}");
            // What is opaque: drop-downs, menus and the Terminal's card.
            foreach (var solid in new[] { "SurfaceRaisedBrush", LiquidPalette.SolidCardKey })
                foreach (var text in new[] { "TextPrimaryBrush", "TextSecondaryBrush", "TextTertiaryBrush", "AccentBrush" })
                {
                    Require(Of(solid).A == 255, $"{glass}: {solid} lets something through");
                    Reads(text, [LiquidStage.Rgb(Of(solid))], solid);
                }
            foreach (var on in new[] { "OnAccentBrush", "ToggleKnobOnBrush" }) Reads(on, [LiquidStage.Rgb(Of("AccentBrush"))], "the accent");
            // A card is a faint fill, with no edge of its own.
            Require(Of("CardBrush").A < 100 && Of("StrokeBrush").A <= 16, $"{glass}: a card is a plate on the glass, or has an edge");
        }

        // In both a brighter gray never shows darker, gray stays gray, and colors keep their hue.
        double lastDark = -1, lastLight = -1;
        for (var v = 0; v <= 255; v++)
        {
            Vector3 dark = LiquidOptics.Dark(new Vector3(v / 255f), LiquidOptics.DarkWhite, LiquidOptics.GlowBottom), lit = LiquidOptics.Lit(new Vector3(v / 255f), LiquidOptics.LightBlack);
            foreach (var c in new[] { dark, lit }) Require(Math.Abs(c.X - c.Y) < 1e-4 && Math.Abs(c.Z - c.Y) < 1e-4, "gray behind the glass is tinted");
            Require(LiquidOptics.Luminance(dark) >= lastDark && LiquidOptics.Luminance(lit) >= lastLight, "a brighter backdrop shows darker");
            (lastDark, lastLight) = (LiquidOptics.Luminance(dark), LiquidOptics.Luminance(lit));
        }
        Require(LiquidOptics.Dark(Vector3.Zero, LiquidOptics.DarkWhite, LiquidOptics.GlowTop).Y is > 0.05f and < 0.12f, "over black the glass is not there, or it is gray");
        Require(LiquidOptics.Dark(new Vector3(0, 0, 1), LiquidOptics.DarkWhite, 0) is { X: 0, Y: 0, Z: > 0.75f } && LiquidOptics.Dark(new Vector3(0.2f), LiquidOptics.DarkWhite, 0).Y > 0.18f, "deep and dark colors are dimmed away");
        Require(LiquidOptics.Lit(Vector3.One, LiquidOptics.LightBlack).Y > 0.999f && LiquidOptics.Lit(new Vector3(1, 0.2f, 0.5f), LiquidOptics.LightBlack) is { X: > 0.99f, Y: < 0.65f }, "white turns gray or a color turns pale behind light glass");
    }

    /// <summary>The shipped code has no way to bring a picture back to the processor, and none to keep or send one; the crashed route is not there either.</summary>
    static void Private()
    {
        var folder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../..", "src/QNotch/Theme/Liquid"));
        foreach (var file in Directory.GetFiles(folder))
        {
            var code = string.Join('\n', File.ReadAllLines(file).Select(l => l.Split("//")[0]));
            foreach (var word in new[] { @"Context\[14\]", "Staging", "CopyPixels", "BitmapEncoder", "File\\.", "Http", "SoftwareBitmap", "HostBackdrop", "BackdropBrush", "CompositionEffect", "BitBlt", "Windows\\.UI\\.Composition" })
                Require(!Regex.IsMatch(code, word), $"{Path.GetFileName(file)} uses {word}");
        }
        // Only the check's own copy maps a texture, so nothing but a check can be what reads one.
        Require(Regex.IsMatch(File.ReadAllText(Path.Combine(folder, "../../../../tests/QNotch.WindowsTests/LiquidStage.cs")), @"Context\[14\]"), "the check for texture reads looks for the wrong call");
    }

    /// <summary>The shipped shader's own pixels, on the WPF thread of the card checks. <paramref name="software"/>: Windows' software renderer.</summary>
    public static void Pixels(bool software = false)
    {
        LiquidEvidence.Dressed(w =>
        {
            using var bench = new LiquidBench(software);
            foreach (var s in new[] { 1.0, 2.0 })
                foreach (var open in new[] { 1.0, 0.4, 0.0 })
                {
                    LiquidStage.Open(w, open);
                    var bent = LiquidMeasure.Lens(bench, LiquidStage.Frame(w, s, Look.LensOnly), Look.LensOnly);
                    Require(bent.Error < 0.8 && bent.Middle < 0.6 && bent.Largest / s > (open == 0 ? 5 : 20), $"{open:0.0} open at {s * 100}%: bends up to {bent.Largest:0.0} px, off by {bent.Error:0.00}, {bent.Middle:0.00} in the middle");
                    var silhouette = LiquidMeasure.Outside(bench, w, LiquidStage.Frame(w, s));
                    Require(silhouette is null, $"{open:0.0} open at {s * 100}%: {silhouette}");
                    var plain = LiquidMeasure.Lens(bench, LiquidStage.Frame(w, s, Look.BlurOnly.LensOnly), Look.BlurOnly.LensOnly);
                    Require(plain.Largest < 0.6 && plain.LargestBottom < 0.6, $"the blur-only control bends by {plain.Largest:0.00} px");
                }

            Silhouettes(bench, w);
            Tones(bench, w);
            LiquidStage.Open(w, 1);
            var frame = LiquidStage.Frame(w, 1);
            // The pictures show the header as it is: every tab has its glyph, and the selected one sits on the indicator.
            var tabs = w.TabStrip.Children.OfType<RadioButton>().ToList();
            Require(tabs.Count > 1 && tabs.All(t => LiquidStage.Tree(t).OfType<TextBlock>().Any(g => g.Text is { Length: 1 } s && s[0] >= '\uE000' && g.ActualWidth > 0)), "a tab in the pictures has no glyph");
            Require((LiquidStage.Box(w, tabs.Single(t => t.IsChecked == true)), LiquidStage.Box(w, w.TabIndicator)) is var (selected, mark) && Math.Abs(selected.Left - mark.Left) < 0.5 && Math.Abs(selected.Width - mark.Width) < 0.5, "the selected tab in the pictures is not on the indicator");
            // Only the glass and its shadow are drawn; the rest of the window is clear, and the glass has no holes.
            var glass = bench.Draw(frame, Look, LiquidStage.Background("mixed", 1));
            Require(glass.Alpha(380, 200) == 1 && glass.Alpha(380, 0) == 1 && glass.Alpha(21.5, 100) == 1 && glass.Alpha(380, 378) == 1, "the glass is not solid");
            Require(glass.Alpha(1, 429) == 0 && glass.Alpha(380, 395) == 0 && glass.Alpha(8, 100) == 0, "something is drawn away from the glass");
            // Colors behind come through under the cards.
            var tones = new[] { "cyan", "magenta", "gold" }.Select(n => LiquidStage.Compose(bench, w, n, 1)).ToList();
            foreach (var card in LiquidStage.Tree(w.TabHost).OfType<CardHost>().Select(c => LiquidStage.Box(w, c)))
                Require(tones.SelectMany(a => tones, (a, b) => (a[card.Left + 8, card.Top + 60] - b[card.Left + 8, card.Top + 60]).Length()).Max() > 0.2, $"the card at {card} hides what is behind it");
            // On black and on white the outline stands out from both sides.
            foreach (var name in new[] { "black", "white" })
            {
                var shown = LiquidStage.Compose(bench, w, name, 1);
                double Luma(double y) => LiquidOptics.Luminance(shown[380, y]);
                var line = Enumerable.Range(376, 8).Select(y => Luma(y)).ToList();
                Require(line.Max() - line.Min() > 0.06, $"the glass has no edge on {name}");
            }
            // An HDR display's frames give the same glass.
            var behind = LiquidStage.Background("page", 1);
            using (var hdr = bench.UploadHdr(behind, 2.5f))
            {
                Picture a = bench.Draw(frame, Look, behind), b = bench.Draw(frame, Look, hdr, 2.5f);
                Require(Enumerable.Range(0, a.Bgra.Length).Max(i => Math.Abs(a.Bgra[i] - b.Bgra[i])) <= 4, "an HDR display shows through in other colors");
            }
            // What changed: nothing in the same picture, something behind the glass, nothing that matters elsewhere on the display.
            LiquidStage.Open(w, 0);
            frame = LiquidStage.Frame(w, 1);
            Picture Dot(int x, int y) { var p = new Picture(behind.Width, behind.Height, [.. behind.Bgra]); p.Bgra[(y * p.Width + x) * 4] ^= 0x7F; return p; }
            using var before = bench.Upload(behind);
            using var same = bench.Upload(behind);
            using var under = bench.Upload(Dot(LiquidStage.Left + 380, 20));
            using var elsewhere = bench.Upload(Dot(LiquidStage.Left + 380, 300));
            Require(!bench.Changed(frame, before, same) && bench.Changed(frame, before, under) && !bench.Changed(frame, before, elsewhere), "what changed behind the glass is told wrong");
            // Past the glass and its shadow, but within what the blur reads; and past that.
            var edge = LiquidStage.Left + frame.Region().Right;
            using (var near = bench.Upload(Dot(edge + 11, 20)))
            using (var past = bench.Upload(Dot(edge + 15, 20)))
                Require(bench.Changed(frame, before, near) && !bench.Changed(frame, before, past), "a change that only the blur reaches is told wrong");
            // The smallest step of one color counts, on an HDR display too.
            var least = new Picture(behind.Width, behind.Height, [.. behind.Bgra]);
            least.Bgra[(20 * least.Width + LiquidStage.Left + 380) * 4 + 1] ^= 1;
            using (var step = bench.Upload(least)) Require(bench.Changed(frame, before, step), "a small change behind the glass is not told");
            using (var hdr = bench.UploadHdr(behind, 2.5f))
            using (var hdrSame = bench.UploadHdr(behind, 2.5f))
            using (var hdrUnder = bench.UploadHdr(least, 2.5f))
                Require(!bench.Changed(frame, hdr, hdrSame, 2.5f) && bench.Changed(frame, hdr, hdrUnder, 2.5f), "what changed on an HDR display is told wrong");

            // Text, on the hardest backgrounds; LiquidEvidence measures all of them.
            foreach (var open in new[] { 1.0, 0.0 })
                foreach (var name in new[] { "white", "yellow", "page", "mixed", "black" })
                {
                    LiquidStage.Open(w, open);
                    foreach (var light in new[] { false, true })
                    {
                        var weak = LiquidMeasure.Text(bench, w, name, 1, light);
                        Require(weak.Count >= (open == 1 ? 12 : 4), $"only {weak.Count} labels were found");
                        if (weak.MinBy(t => t.Ratio / t.Least) is { } worst && worst.Ratio < worst.Least) throw new InvalidOperationException($"\"{worst.Text}\" on {name} is {worst.Ratio:0.00}:1 on {(light ? "light" : "dark")} glass");
                    }
                }
        });
    }

    /// <summary>The glass ends where the notch ends, at every moment, tucked and with the glance strip too. The glass of the version before this one, a wrapper of
    /// 5 to 12 DIPs around the notch, has to fail the same check.</summary>
    static void Silhouettes(LiquidBench bench, NotchWindow w)
    {
        void Is(string what) { if (LiquidMeasure.Outside(bench, w, LiquidStage.Frame(w, 1)) is { } wrong) throw new InvalidOperationException($"{what}: {wrong}"); }
        foreach (var at in new[] { 0, 0.06, 0.15, 0.3, 0.5, 0.7, 0.9, 1.02, 1 })
        {
            LiquidStage.Open(w, at);
            Is($"{at:0.00} open");
            var frame = LiquidStage.Frame(w, 1);
            var (box, over) = (frame.Surface.Box, at < 0.5 ? 8 : 12);
            box.Inflate(over, 0);
            box.Height += over;
            var wrapper = frame with { Surface = frame.Surface with { Box = box, Radius = frame.Surface.Radius + over } };
            Require(LiquidMeasure.Outside(bench, w, wrapper) is not null, "a wrapper around the notch passes as the notch");
        }
        LiquidStage.Open(w, 0);
        foreach (var tuck in new[] { 0.3, 0.7, 1.0, 0.0 })
        {
            typeof(NotchWindow).GetField("_tuck", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(w, tuck);
            typeof(NotchWindow).GetMethod("ApplyTuck", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(w, []);
            LiquidStage.Layout(w);
            Is($"{tuck:0.0} tucked");
        }
        LiquidStage.Glance(w, true);
        LiquidStage.Layout(w);
        Is("with the glance strip");
        var two = LiquidStage.Frame(w, 2);
        var drawn = bench.Draw(two, Look, LiquidStage.Background("white", 2));
        double middle = (two.Glance!.Value.Box.Left + two.Glance.Value.Box.Right) / 2, gap = (two.Surface.Box.Bottom + two.Glance.Value.Box.Top) / 2;
        Require(two.Glance.Value.Box.Top - two.Surface.Box.Bottom > 8 && drawn.Alpha(middle, gap) < 0.2, "the pill and the glance strip are one piece");
        LiquidStage.Glance(w, false);
        LiquidStage.Layout(w);
    }

    /// <summary>Light or dark: what the graphics card says about the part behind the notch, and what each glass makes of it.</summary>
    static void Tones(LiquidBench bench, NotchWindow w)
    {
        Vector3 Gray(double v) => new((float)v);
        foreach (var s in new[] { 1.0, 2.0 })
            foreach (var open in new[] { 1.0, 0.0 })
            {
                LiquidStage.Open(w, open);
                var frame = LiquidStage.Frame(w, s);
                int wide = LiquidStage.Background("gray", s).Width, high = LiquidStage.Background("gray", s).Height;
                var at = frame.Judge();
                Require(at.Width == (open == 1 ? NotchWindow.PanelW : w.PillWidth) * s && at.Height == (open == 1 ? NotchWindow.PanelH : NotchWindow.PillH) * s && at.Top == 0, $"the glass asks about {at}");
                bool Bright(Func<double, double, Vector3> color, float limit = LiquidOptics.LightFrom) => bench.IsBright(frame, Picture.Make(wide, high, color), limit);
                foreach (var v in new[] { 0.1, 0.3, 0.5, 0.8 }) Require(Bright((_, _) => Gray(v), (float)v - 0.01f) && !Bright((_, _) => Gray(v), (float)v + 0.01f), $"gray {v} is not found to be as bright as it is");
                // Only what is behind the notch counts, and all of it: a page that is mostly white is bright, whatever its text and the rest of the display.
                bool Behind(double x, double y) => x - frame.Left >= at.Left && x - frame.Left < at.Right && y < at.Bottom;
                Require(!Bright((x, y) => Gray(Behind(x, y) ? 0 : 1)) && Bright((x, y) => Gray(Behind(x, y) ? 1 : 0)), "what is next to the notch decides about its glass");
                Require(Bright((x, y) => Gray(x - frame.Left < at.Left + at.Width * 0.7 ? 1 : 0)) && !Bright((x, y) => Gray(x - frame.Left < at.Left + at.Width * 0.3 ? 1 : 0)), "the glass goes by a part of what is behind it");
                foreach (var (name, light) in new[] { ("white", true), ("page", true), ("yellow", true), ("black", false), ("code", false), ("gray", true), ("mixed", open == 1) })
                    Require(bench.IsBright(frame, LiquidStage.Background(name, s)) == light, $"on {name} the glass is {(light ? "dark" : "light")}");
                using var hdr = bench.UploadHdr(LiquidStage.Background("gray", s), 2.5f);
                Require(bench.IsBright(frame, hdr, 0.49f, 2.5f) && !bench.IsBright(frame, hdr, 0.51f, 2.5f), "an HDR display counts as brighter or darker than it is");
            }
        // While it opens, the whole panel is asked about from the first moment.
        LiquidStage.Open(w, 0.2);
        Require(LiquidStage.Frame(w, 1).Judge() is { Width: NotchWindow.PanelW, Height: NotchWindow.PanelH }, "while the notch opens, the glass asks about another part in every frame");

        // One piece: the body is the same right up to the line on its edge, which is thin. Light glass is bright on white, and colors stay colors in both.
        LiquidStage.Open(w, 1);
        foreach (var s in new[] { 1.0, 2.0 })
        {
            var f = LiquidStage.Frame(w, s);
            double left = f.Surface.Box.Left, y = 200 * s;
            foreach (var (name, light) in new[] { ("white", true), ("white", false), ("black", false), ("black", true), ("cyan", false), ("cyan", true) })
            {
                var shown = bench.Draw(f, Look, LiquidStage.Background(name, s), light);
                var body = shown[left + 60 * s, y];
                Require((shown[left + 6 * s, y] - body).Length() < 0.03f, $"{(light ? "light" : "dark")} glass on {name} is another color 6 DIPs from its edge than in the middle");
                Require(light || (shown[left + 0.5, y] - body).Length() > 0.15f, $"dark glass on {name} has no line on its edge");
            }
            float Body(string name, bool light) => LiquidOptics.Brightness(bench.Draw(f, Look, LiquidStage.Background(name, s), light)[left + 60 * s, y]);
            Require(Body("white", true) > 0.93f && Body("white", false) < 0.42f && Body("black", true) > 0.55f && Body("black", false) < 0.12f, "the glasses are not light and dark");
            foreach (var light in new[] { true, false })
                Require(bench.Draw(f, Look, LiquidStage.Background("cyan", s), light)[left + 60 * s, y] is var c && c.Y - c.X > 0.25f, $"cyan is gray behind {(light ? "light" : "dark")} glass: {c}");
        }
    }

    /// <summary>The notch window's side: each reason not to run, in order; Frost whole again after a failure; the exclusion from capture only while it runs. No
    /// capture starts: each try meets a failure put in its place.</summary>
    public static void Window()
    {
        try { new Direct3D(LiquidGlass.Software).Dispose(); } catch (Exception) { LiquidGlass.Software = true; } // a build server without a graphics card
        var (open, capture) = (LiquidGlass.Open, CaptureExclusion.IsOn);
        var (makeHost, make) = (NotchWindow.MakeLiquidHost, NotchWindow.MakeLiquid);
        var frost = SurfaceStyles.BuiltIn("frost");
        ThemeManager.Apply(new GeneralSettings { Theme = ThemeChoice.Dark });
        (ThemeManager.TransparencyOffOverride, ThemeManager.ContrastOverride) = (false, false);
        try
        {
            LiquidGlass.Open = (_, _, _, _, _) => throw new InvalidOperationException("check: no capture here");
            CaptureExclusion.Set(false);
            ThemeManager.SetStyle(frost);
            var off = new NotchWindow { Offscreen = true };
            off.InitHandle();
            CaptureExclusion.Cover(off);
            Require(off.LiquidBlocked() == "off" && off.Liquid is null && off.LiquidHost is null && !CaptureExclusion.IsOn && IsFrost(off, frost), "off, the notch is not plain Frost");

            ThemeManager.SetStyle(null);
            off.LiquidWanted = true;
            Require(off.LiquidBlocked() == "style" && off.Liquid is null && LiquidStatus.Current.State == "style", "liquid glass runs with Default");
            off.LiquidWanted = false;
            off.Close();

            var diagnostic = new NotchWindow { Offscreen = true, LiquidForbidden = true };
            ThemeManager.SetStyle(frost);
            diagnostic.InitHandle();
            diagnostic.LiquidWanted = true;
            Require(diagnostic.LiquidBlocked() == "diagnostic" && diagnostic.Liquid is null && !CaptureExclusion.IsOn && IsFrost(diagnostic, frost), "a diagnostics run starts liquid glass");
            diagnostic.Close();
            if (!ScreenCapture.OsSupported) return;

            var w = new NotchWindow { Offscreen = true };
            w.InitHandle();
            CaptureExclusion.Cover(w);
            foreach (var (name, set, clear) in new (string, Action, Action)[]
            {
                ("transparency", () => ThemeManager.TransparencyOffOverride = true, () => ThemeManager.TransparencyOffOverride = false),
                ("contrast", () => ThemeManager.ContrastOverride = true, () => ThemeManager.ContrastOverride = false),
            })
            {
                set();
                ThemeManager.RefreshTransparency();
                w.LiquidWanted = true;
                Require(w.LiquidBlocked() == name && w.Liquid is null && !CaptureExclusion.IsOn, $"{name}: liquid glass runs");
                w.LiquidWanted = false;
                clear();
                ThemeManager.RefreshTransparency();
            }

            // It starts: the notch is out of every capture at once, its own window sits under it, and Frost stays until there is a picture.
            w.LiquidWanted = true;
            Require(LiquidStatus.Current.State == "starting" && w.Liquid is not null && !w.IsLiquid && IsFrost(w, frost), $"liquid glass does not start ({LiquidStatus.Current.State})");
            var host = w.LiquidHost!.Hwnd;
            Require(CaptureExclusion.IsExcluded(w.Hwnd) && CaptureExclusion.IsExcluded(host), $"the notch can be in the picture it captures (notch {CaptureExclusion.IsExcluded(w.Hwnd)}, glass {CaptureExclusion.IsExcluded(host)})");
            CaptureExclusion.Set(true);
            CaptureExclusion.Set(false);
            Require(CaptureExclusion.IsExcluded(w.Hwnd) && CaptureExclusion.IsExcluded(host), "the setting puts the notch back into captures while liquid glass runs");
            Require(Native.ClassNameOf(host) == LiquidHost.ClassName && !Native.IsWindowVisible(host) && GetWindow(w.Hwnd, 4) == host, "the glass's window shows before it has a picture, or does not own the notch");
            var style = (long)Native.GetWindowLongPtr(host, Native.GWL_EXSTYLE);
            Require((style & LiquidHost.ExStyle) == LiquidHost.ExStyle && SendMessageW(host, 0x84, 0, 0) == -1 && SendMessageW(host, 0x21, w.Hwnd, 0) == 3, "the glass's window takes the pointer or activation");
            // The game bar: everything away, then back.
            w.EnterGameBar();
            Require(LiquidStatus.Current.State == "game-bar" && w.Liquid is null && !IsWindow(host) && !CaptureExclusion.IsOn && IsFrost(w, frost), "the game bar keeps liquid glass");
            w.ExitGameBar();
            Require(w.Liquid is not null && LiquidStatus.Current.State == "starting", "liquid glass does not come back after the game bar");

            // It cannot run: Frost, one clear reason, no window left, and the setting decides about captures again.
            foreach (var (failure, code) in new (Exception, string)[] { (new LiquidUnavailableException("border", "check"), "border"), (new InvalidOperationException("check"), "failed") })
            {
                w.LiquidWanted = false;
                LiquidGlass.Open = (_, _, _, _, _) => throw failure;
                w.LiquidWanted = true;
                host = w.LiquidHost!.Hwnd;
                w.Liquid!.Move(w.LiquidNow(Look, 1, 0, 0, 760, 430), new LiquidDisplay(1, default, "check", 0));
                w.Liquid.Run(true);
                Pump(() => LiquidStatus.Current.State == code, LongMs, $"{code} is never reported");
                Require(w.Liquid is null && w.LiquidHost is null && !IsWindow(host) && IsWindow(w.Hwnd) && !CaptureExclusion.IsExcluded(w.Hwnd) && IsFrost(w, frost), $"{code}: Frost is not back whole");
                var owner = GetWindow(w.Hwnd, 4);
                Require(owner == 0 || (IsWindow(owner) && Native.ClassNameOf(owner) != LiquidHost.ClassName), $"{code}: the notch is owned by a dead window");
                ThemeManager.SetStyle(frost);
                Require(w.LiquidBlocked() == code && w.Liquid is null, $"{code}: it is tried again without being asked");
            }

            // It does not even start, before or after its window is made: the user's own setting decides about captures again, whichever it is.
            foreach (var hidden in new[] { false, true })
                foreach (var step in new[] { "window", "glass" })
                {
                    w.LiquidWanted = false;
                    CaptureExclusion.Set(hidden);
                    host = 0;
                    NotchWindow.MakeLiquidHost = above => step == "window" ? throw new InvalidOperationException("check") : makeHost(above);
                    NotchWindow.MakeLiquid = (hwnd, _, _, _) => { host = hwnd; Require(CaptureExclusion.IsExcluded(w.Hwnd) && CaptureExclusion.IsExcluded(hwnd), "the glass starts with the notch in captures"); throw new InvalidOperationException("check"); };
                    w.LiquidWanted = true;
                    Require(LiquidStatus.Current.State == "failed" && w.Liquid is null && w.LiquidHost is null && !IsWindow(host) && IsWindow(w.Hwnd) && IsFrost(w, frost), $"no {step}: Frost is not back whole");
                    Require(CaptureExclusion.IsOn == hidden && CaptureExclusion.IsExcluded(w.Hwnd) == hidden, $"no {step}: the notch is {(hidden ? "back in" : "still left out of")} captures against the setting");
                    (NotchWindow.MakeLiquidHost, NotchWindow.MakeLiquid) = (makeHost, make);
                }
            CaptureExclusion.Set(false);
            w.Close();
        }
        finally
        {
            LiquidGlass.Open = open;
            (NotchWindow.MakeLiquidHost, NotchWindow.MakeLiquid) = (makeHost, make);
            (ThemeManager.TransparencyOffOverride, ThemeManager.ContrastOverride) = (null, null);
            ThemeManager.SetStyle(null);
            CaptureExclusion.Set(capture);
            LiquidStatus.Current.State = "off";
        }
    }

    /// <summary>A picture never outlives its turn (<see cref="LiquidGlass"/>). The running glass with a made-up display, in the window of a notch that is never shown.</summary>
    public static void Turns()
    {
        if (!ScreenCapture.OsSupported) return;
        var (open, capture, first) = (LiquidGlass.Open, CaptureExclusion.IsOn, LiquidGlass.FirstMs);
        ThemeManager.Apply(new GeneralSettings { Theme = ThemeChoice.Dark });
        (ThemeManager.TransparencyOffOverride, ThemeManager.ContrastOverride) = (false, false);
        ThemeManager.SetStyle(SurfaceStyles.BuiltIn("frost"));
        var picture = LiquidStage.Background("mixed", 1);
        var sources = new System.Collections.Concurrent.ConcurrentQueue<MadeUp>();
        var blank = false;
        try
        {
            LiquidGlass.Open = (d3d, display, _, arrived, _) => { var s = new MadeUp(d3d, display, arrived, picture.Width, picture.Height, Volatile.Read(ref blank) ? null : picture); sources.Enqueue(s); return s; };
            var w = new NotchWindow { Offscreen = true };
            w.InitHandle();
            CaptureExclusion.Cover(w);
            var display = Display(1);
            w.ActiveDisplay = () => display;
            w.Reposition(); // the notch says where it is itself; the window stays far outside every display
            w.LiquidWanted = true;
            LiquidGlass glass = w.Liquid!;
            MadeUp Newest() => sources.Last();
            void Up(string what) { Pump(() => LiquidStatus.Current.State == "on", LongMs, $"{what}: no picture comes up"); Require(glass.Holds && w.IsLiquid && w.LiquidHost!.Wanted, $"{what}: the notch does not wear the glass"); }
            bool Down() => !w.IsLiquid && !w.LiquidHost!.Wanted;
            // A new capture without a picture: nothing of the last one shows, however long it takes. Then its own picture does.
            void Waits(MadeUp old, string what)
            {
                Pump(() => Newest() != old, LongMs, $"{what}: no new capture");
                Pump(() => old.Disposed && !glass.Holds, LongMs, $"{what}: the old capture or its picture stays");
                var until = Environment.TickCount64 + 150;
                while (Environment.TickCount64 < until) { Pump(() => true, 1, ""); Require(Down() && !glass.Holds, $"{what}: the old picture is back"); Thread.Sleep(5); }
                Volatile.Write(ref blank, false);
                Newest().Post(picture);
                Up(what);
            }

            glass.Run(true);
            Up("the start");

            // Out of sight and back.
            var last = Newest();
            blank = true;
            w.Cloak(true);
            Require(Down(), "cloaked, the notch keeps the glass until the next report");
            Pump(() => last.Disposed && !glass.Holds, LongMs, "cloaked, the capture or its picture stays");
            w.Cloak(false); // never shown, so the glass is asked to run by hand
            glass.Run(true);
            Waits(last, "cloaked and back");

            // Off and on again before the glass's thread has looked: still a capture of its own.
            last = Newest();
            blank = true;
            w.Cloak(true);
            w.Cloak(false);
            glass.Run(true);
            Require(Down(), "a short pause keeps the glass");
            Waits(last, "a short pause");

            // Another display, as the notch reports it.
            last = Newest();
            blank = true;
            display = Display(2);
            w.Reposition();
            Require(Down(), "on another display, the notch keeps the old one's picture until the next report");
            Waits(last, "another display");
            Require(Newest().Display.Device == display.Device, "the wrong display is captured");

            // The capture ends by itself.
            last = Newest();
            blank = true;
            last.End();
            Waits(last, "an ended capture");

            // A report that was on its way when the notch went out of sight comes too late.
            last = Newest();
            blank = true;
            w.Cloak(true);
            w.Cloak(false);
            glass.Run(true);
            while (Newest() == last) Thread.Sleep(5);
            var drawn = Volatile.Read(ref glass.Drawn);
            Newest().Post(picture);
            while (Volatile.Read(ref glass.Drawn) == drawn) Thread.Sleep(5); // the report waits in the dispatcher, which does not run here
            Thread.Sleep(100);
            w.Cloak(true);
            Pump(() => !glass.Holds, LongMs, "cloaked, the picture stays");
            Require(Down(), "a late report puts the old picture back");
            w.Cloak(false);

            // No first picture ever: a few tries, then Frost for good, with nothing left.
            LiquidGlass.FirstMs = 150;
            var before = sources.Count;
            blank = true;
            glass.Run(true);
            Pump(() => LiquidStatus.Current.State == "failed", LongMs, "a capture without a picture is waited for forever");
            Require(sources.Count - before == 3 && sources.All(s => s.Disposed) && w.Liquid is null && !CaptureExclusion.IsOn, $"{sources.Count - before} tries for a capture without a picture, or something stays");
            LiquidGlass.FirstMs = first;

            // Turned off while Windows has not answered yet: the wait ends at once and nothing starts after it.
            foreach (var what in new[] { "paused", "off" })
            {
                var (asked, late) = (false, 0);
                LiquidGlass.Open = (_, _, _, _, wanted) =>
                {
                    Volatile.Write(ref asked, true);
                    ScreenCapture.Begin(async () => { await Task.Delay(1500); return AppCapabilityAccessStatus.Allowed; }, () => { }, () => true, () => Interlocked.Increment(ref late), wanted);
                    throw new InvalidOperationException("check: started");
                };
                w.LiquidWanted = false;
                w.LiquidWanted = true;
                w.Liquid!.Run(true);
                Pump(() => Volatile.Read(ref asked), LongMs, $"{what}: Windows is never asked");
                var clock = Stopwatch.StartNew();
                if (what == "paused") w.Liquid.Run(false); else w.LiquidWanted = false;
                Require(clock.ElapsedMilliseconds < 1000, $"{what}: the notch waits for Windows' permission");
                Thread.Sleep(1800);
                Require(late == 0 && (w.Liquid is null) == (what == "off"), $"{what}: the capture starts late");
            }
            w.Close();
        }
        finally
        {
            (LiquidGlass.Open, LiquidGlass.FirstMs) = (open, first);
            (ThemeManager.TransparencyOffOverride, ThemeManager.ContrastOverride) = (null, null);
            ThemeManager.SetStyle(null);
            CaptureExclusion.Set(capture);
            LiquidStatus.Current.State = "off";
        }
    }

    /// <summary>The running glass and the pictures Windows gives it: which ones are taken, looked at and drawn, and how often they may come. A made-up display says where
    /// it changed, truly or not; the glass's window belongs to a notch that is never shown.</summary>
    public static void News()
    {
        if (!ScreenCapture.OsSupported) return;
        var (open, sure, tone) = (LiquidGlass.Open, LiquidGlass.SureMs, LiquidGlass.ToneMs);
        MadeUp? made = null;
        var (first, up, opened) = (LiquidStage.Background("code", 1), 0, 0); // dark behind the pill and the panel, so the glass has no reason to turn
        var tones = new System.Collections.Concurrent.ConcurrentQueue<bool>();
        try
        {
            LiquidGlass.ToneMs = int.MaxValue; // light or dark comes at the end; until then no question about it may look at a picture
            LiquidGlass.SureMs = int.MaxValue; // a slow build server must not make the glass look at a picture for that reason
            LiquidGlass.Open = (d3d, display, _, arrived, _) => { opened++; return made = new MadeUp(d3d, display, arrived, first.Width, first.Height, first); };
            var w = new NotchWindow { Offscreen = true };
            w.InitHandle();
            using var host = new LiquidHost(w.Hwnd);
            using var glass = new LiquidGlass(host.Hwnd, [], (on, _, _) => { if (on) Interlocked.Increment(ref up); }, (light, _) => { Require(light || up > 0 || tones.IsEmpty, "told twice"); tones.Enqueue(light); });
            LiquidFrame Shape(double width, double height) => new(LiquidStage.Left, 0, 760, 430, 1, LiquidOptics.Shape(new Rect(380 - width / 2, 0, width, height), 16, open: true, 1, Look), null);
            var (pill, panel, screen) = (Shape(240, 38), Shape(720, 380), new LiquidDisplay(1, default, "check", 0));
            Picture Dot(int x, int y) { var b = made!.Now; var p = new Picture(b.Width, b.Height, [.. b.Bgra]); p.Bgra[(y * p.Width + x) * 4 + 1] ^= 0x7F; return p; }
            static Area[] At(int x, int y) => [new(x, y, x + 1, y + 1)];
            (int Drawn, int Compared, int Views, int Takes) Count() => (Volatile.Read(ref glass.Drawn), Volatile.Read(ref glass.Compared), Volatile.Read(ref made!.Views), Volatile.Read(ref made.Takes));
            (int Drawn, int Compared, int Views, int Takes) Since((int Drawn, int Compared, int Views, int Takes) was) { var n = Count(); return (n.Drawn - was.Drawn, n.Compared - was.Compared, n.Views - was.Views, n.Takes - was.Takes); }
            // What one thing that happens leads to: exactly this, however long it takes, and then a moment for what it should not do.
            void Leads(Action what, (int Drawn, int Compared, int Views, int Takes) to, string otherwise)
            {
                var was = Count();
                what();
                var until = Environment.TickCount64 + LongMs;
                while (Since(was) != to && Environment.TickCount64 < until && Since(was) is var n && n.Drawn <= to.Drawn && n.Compared <= to.Compared && n.Views <= to.Views && n.Takes <= to.Takes) Thread.Sleep(2);
                Thread.Sleep(80);
                Require(Since(was) == to, $"{otherwise}: {Since(was)} instead of {to}");
            }
            // It draws, once or more.
            int Draws(Action what)
            {
                var was = Count();
                what();
                Pump(() => Since(was).Drawn > 0, LongMs, "the glass does not draw a picture");
                return Rest(80) - was.Drawn;
            }
            // Nothing is drawn for a while: how many pictures it was by then.
            int Rest(int ms)
            {
                var (drawn, since, until) = (-1, 0L, Environment.TickCount64 + LongMs);
                while (Count().Drawn != drawn || Environment.TickCount64 - since < ms)
                {
                    if (Count().Drawn != drawn) (drawn, since) = (Count().Drawn, Environment.TickCount64);
                    Require(Environment.TickCount64 < until, "the glass never stops drawing");
                    Thread.Sleep(2);
                }
                return drawn;
            }

            glass.Move(pill, screen);
            glass.Run(true);
            Pump(() => Volatile.Read(ref up) == 1, LongMs, "no picture comes up");
            Require(Count() is (1, 0, 1, 1) && tones.SequenceEqual([false]), $"the first picture: {Count()}, told {string.Join(", ", tones)}");
            const int x = LiquidStage.Left + 380;
            var region = pill.Region();

            // Elsewhere: taken, so that it is the newest, and not looked at. In the open panel's place, for what comes next.
            Leads(() => made!.Post(Dot(x, 300), At(x, 300)), (0, 0, 0, 1), "a change that is told to be elsewhere is looked at");
            var newest = made!.Now;
            Leads(() => glass.Move(panel, screen), (1, 0, 1, 0), "the open panel is not drawn from the newest picture");
            Require(made.Seen == newest, "the open panel is not drawn from the newest picture");
            Leads(() => { }, (0, 0, 0, 0), "a still display is looked at or drawn");
            Leads(() => made.Post(Dot(x, 300), At(x, 300)), (1, 1, 1, 1), "a change behind the open panel is not drawn once");

            // A picture that waits while the shape changes is taken first.
            newest = Dot(x, 320);
            Require(Draws(() => { made.Post(newest, At(x, 320)); glass.Move(Shape(700, 360), screen); }) is 1 or 2 && made.Seen == newest, "a new shape is drawn from an older picture");
            Draws(() => glass.Move(pill, screen));

            // Behind the glass: one drawing for a change, none for a picture that only says so, as the glass's own drawing does.
            Leads(() => made.Post(Dot(x, 20), At(x, 20)), (1, 1, 1, 1), "a change behind the glass is not drawn once");
            Leads(() => made.Post(made.Now, At(x, 20)), (0, 1, 1, 1), "the same picture is drawn again: the glass would keep itself busy");
            var blur = LiquidStage.Left + region.Right + 10;
            Leads(() => made.Post(Dot(blur, 20), At(blur, 20)), (1, 1, 1, 1), "a change that only the blur reaches is not drawn");
            // Nobody says where: an older Windows, an empty list, an area that makes no sense.
            foreach (var report in new Area[]?[] { null, [], [new(-9, 300, 5, 310)] })
            {
                Leads(() => made.Post(Dot(x, 300), report), (0, 1, 1, 1), "without a usable report the picture is not compared, or drawn for nothing");
                Leads(() => made.Post(Dot(x, 20), report), (1, 1, 1, 1), "without a usable report a change is not drawn");
            }
            // Two at once: the first one's change still counts.
            Require(Draws(() => { var a = Dot(x, 22); made.Post(a, At(x, 22)); made.Post(Dot(x, 300), At(x, 300)); }) == 1, "a change in a picture that was passed over is lost");

            // A report that is wrong: what was skipped is not forgotten, and shows once Windows' word is too old, with the next picture.
            Leads(() => made.Post(Dot(x, 24), At(x, 300)), (0, 0, 0, 1), "the report is not used");
            LiquidGlass.SureMs = 100;
            Thread.Sleep(120);
            Leads(() => made.Post(Dot(x, 301), At(x, 301)), (1, 1, 1, 1), "a change that was not reported never shows");
            LiquidGlass.SureMs = int.MaxValue;

            // Quiet for a while: less often. A change or a move brings the full rate back, with the very picture or move.
            void Quiet(bool behind)
            {
                for (var i = 0; i < LiquidGlass.QuietFrames; i++)
                {
                    Require(!made.Slow, $"less often after {i} pictures");
                    var was = Count().Takes;
                    made.Post(made.Now, At(x, behind ? 20 : 300));
                    while (Count().Takes == was) Thread.Sleep(1);
                }
                Pump(() => made.Slow, LongMs, "a quiet display is still taken at the full rate");
            }
            Draws(() => made.Post(Dot(x, 20), At(x, 20))); // counts from here
            Quiet(behind: false);
            Draws(() => made.Post(Dot(x, 20), At(x, 20)));
            Require(!made.Slow, "something moves behind the glass, and the pictures keep coming less often");
            Quiet(behind: true);
            Draws(() => glass.Move(panel, screen));
            Require(!made.Slow, "the notch opens, and the pictures keep coming less often");
            Require(opened == 1, "the capture was started again");

            // Light or dark: so far everything was dark. A bright page turns the glass, in a few pictures, told once and halfway; then it rests.
            // What flickers behind it does not turn it back and forth, and the last word counts although no picture comes after it.
            LiquidGlass.ToneMs = tone;
            Require(tones.Count == 1, $"the dark glass turned by itself: {string.Join(", ", tones)}");
            Picture page = LiquidStage.Background("page", 1), dark = LiquidStage.Background("black", 1);
            int Turn(Picture p, bool light)
            {
                var (was, told) = (Count().Drawn, tones.Count);
                made.Post(p);
                Pump(() => tones.Count > told, LongMs, $"the glass does not turn {(light ? "light" : "dark")}");
                Thread.Sleep(LiquidGlass.TurnMs + 100);
                var drawn = Rest(250); // or the glass goes on drawing after it has turned
                Require(tones.Count == told + 1 && tones.Last() == light, $"turning {(light ? "light" : "dark")}, the notch is told {string.Join(", ", tones)}");
                return drawn - was;
            }
            var steps = Turn(page, true);
            Require(steps is > 3 and < 40, $"the glass turns in {steps} pictures");
            Turn(dark, false);
            Thread.Sleep(LiquidGlass.ToneMs);
            var before = tones.Count;
            for (var i = 0; i < 20; i++) { made.Post(i % 2 == 0 ? page : dark); Thread.Sleep(15); }
            made.Post(page);
            Pump(() => tones.Last(), LongMs, "the last picture does not decide");
            Thread.Sleep(LiquidGlass.ToneMs + LiquidGlass.TurnMs + 100);
            Require(tones.Last() && tones.Count - before <= 3, $"a flickering display turns the glass {tones.Count - before} times");
            w.Close();
        }
        finally { (LiquidGlass.Open, LiquidGlass.SureMs, LiquidGlass.ToneMs) = (open, sure, tone); }
    }

    static MonitorInfo Display(int n) => Monitors.Get(0) with { Handle = n, Device = $"check {n}" };

    static bool IsFrost(NotchWindow w, ThemeFile frost) =>
        !w.IsLiquid && w.Surface.Background is LinearGradientBrush b && b.GradientStops[0].Color == frost.Top && w.GlassSheen.Finish == frost.Glass && w.GlanceGlassSheen.Finish == frost.Glass
        && w.GlassLight.Finish == frost.Glass && w.TryFindResource(LiquidPalette.SolidCardKey) is null && w.FindResource("CardBrush") is SolidColorBrush c && c.Color == frost.Card;

    /// <summary>For what has to come. Waiting ends with it, so only a failure takes this long; a build server draws in software and compiles the shaders anew with every start.</summary>
    internal const int LongMs = 30_000;

    static void Pump(Func<bool> done, int ms, string what)
    {
        var until = Environment.TickCount64 + ms;
        while (!done())
        {
            Require(Environment.TickCount64 < until, what);
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Thread.Sleep(5);
        }
    }

    static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    [LibraryImport("user32.dll")] private static partial nint GetWindow(nint hwnd, int cmd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsWindow(nint hwnd);
    [LibraryImport("user32.dll")] private static partial nint SendMessageW(nint hwnd, uint msg, nint wParam, nint lParam);
}
