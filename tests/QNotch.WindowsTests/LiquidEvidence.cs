using System.IO;
using System.Numerics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using QNotch.Core;
using QNotch.Shell;
using QNotch.Theme;
using QNotch.Theme.Liquid;

/// <summary>
/// <c>--liquid-evidence &lt;folder&gt;</c>: pictures and measurements of the shipped liquid glass shader with a real Home and pill over made-up backgrounds. It opens no
/// window, starts no capture and uses no compositor; it reads nothing from the screen. With <c>--looks</c> after the folder only the pictures of both glasses, and which one the
/// app shows over each background.
/// </summary>
internal static class LiquidEvidence
{
    /// <summary>Runs on an STA thread with the app's resources and Liquid Glass on, as the notch has them.</summary>
    public static void OnStage(Action<NotchWindow> run) => OnThread(() => Dressed(run));

    public static void OnThread(Action run)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current is null)
                {
                    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/QNotch;component/Theme/Theme.Dark.xaml") });
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/QNotch;component/Theme/Styles.xaml") });
                }
                run();
                Application.Current!.Shutdown();
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new InvalidOperationException("Liquid glass evidence failed", failure);
    }

    /// <summary>A notch window in Liquid Glass with its clear look, filled with made-up data. It is never shown.</summary>
    public static void Dressed(Action<NotchWindow> run)
    {
        ThemeManager.Apply(new GeneralSettings { Theme = ThemeChoice.Dark });
        ThemeManager.SetStyle(SurfaceStyles.Liquid);
        try
        {
            var w = new NotchWindow { Offscreen = true };
            LiquidStage.Fill(w);
            w.DressLiquid(true);
            run(w);
            w.DressLiquid(false);
            w.Close();
        }
        finally { ThemeManager.SetStyle(null); }
    }

    static QNotch.Modules.Ai.AiTab AiTab()
    {
        var state = new QNotch.Modules.Ai.AiState { HasProviders = true, NoProviders = false, HasApps = false, NoApps = false };
        foreach (var (id, name, plan, used) in new[] { ("one", "Assistant", "Pro", new[] { 34, 71 }), ("two", "Helper", "", [12, 88]), ("three", "Writer", "Team", [55, 20]) })
        {
            var p = new QNotch.Modules.Ai.AiProviderItem(id, name) { Plan = plan, Status = QNotch.Modules.Ai.UsageStatus.Ok, UpdatedText = "Updated 2 min ago" };
            foreach (var (label, percent) in new[] { ("5 hours", used[0]), ("Week", used[1]) })
                p.Windows.Add(new QNotch.Modules.Ai.AiWindowItem { Label = label, UsedPercent = percent, UsedText = $"{percent}%", LeftText = $"{100 - percent}% left", ResetText = "Resets in 3 h" });
            state.Providers.Add(p);
        }
        return new QNotch.Modules.Ai.AiTab(null!) { DataContext = state };
    }

    static UIElement Sheet(string folder)
    {
        var module = new QNotch.Modules.Calculator.CalculatorModule();
        module.Initialize(new QNotch.Modules.ModuleContext
        {
            Bus = new EventBus(System.Windows.Threading.Dispatcher.CurrentDispatcher), Dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher, Settings = new SettingsStore { ReadOnly = true }, Cards = new(), Tabs = new(),
            SettingsSections = new(), Segments = new(), Search = new(), Shell = null!, Hotkeys = null!, Shortcuts = null!, Sounds = null!,
        });
        return new Calc.Windows.CalculatorSurface(module, QNotch.Modules.Calculator.CalculatorSession.OpenDemo(folder));
    }

    /// <summary>Both glasses with a real Home and pill, over what is usually behind a notch.</summary>
    public static int Looks(string folder)
    {
        Directory.CreateDirectory(folder);
        OnStage(w =>
        {
            using var bench = new LiquidBench();
            string Chosen(string name, double open)
            {
                LiquidStage.Open(w, open);
                return bench.IsBright(LiquidStage.Frame(w, 2), LiquidStage.Background(name, 2)) ? "light" : "dark";
            }
            foreach (var name in new[] { "white", "page", "mixed", "code", "black" })
            {
                Console.WriteLine($"{name}: the app shows the panel {Chosen(name, 1)} and the pill {Chosen(name, 0)}");
                foreach (var light in new[] { false, true })
                {
                    LiquidStage.Open(w, 1);
                    LiquidStage.Compose(bench, w, name, 2, null, light).Save(Path.Combine(folder, $"home-{name}-{(light ? "light" : "dark")}.png"));
                    LiquidStage.Open(w, 0);
                    LiquidStage.Compose(bench, w, name, 2, null, light).Crop(300, 0, 920, 168).Save(Path.Combine(folder, $"pill-{name}-{(light ? "light" : "dark")}.png"));
                }
            }
        });
        return 0;
    }

    public static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        var ok = true;
        OnStage(w =>
        {
            using var bench = new LiquidBench();
            var look = LiquidLook.Standard;
            void Save(Picture p, string name) => p.Save(Path.Combine(folder, name + ".png"));
            Picture Pill(string background, double s, LiquidLook? l = null)
            {
                var all = LiquidStage.Compose(bench, w, background, s, l);
                return all.Crop((int)(150 * s), 0, (int)(460 * s), (int)(84 * s));
            }

            LiquidStage.Open(w, 1);
            foreach (var name in new[] { "mixed", "white", "black", "page", "code", "grid" }) Save(LiquidStage.Compose(bench, w, name, 1), "home-" + name);
            foreach (var name in new[] { "mixed", "page", "white", "black" }) Save(LiquidStage.Compose(bench, w, name, 2), $"home-{name}-200");
            foreach (var name in new[] { "mixed", "page", "code" }) Save(bench.Draw(LiquidStage.Frame(w, 2), look, LiquidStage.Background(name, 2)).Over(LiquidStage.Background(name, 2), 200), $"material-{name}-200");
            foreach (var s in new[] { 1.0, 2.0 })
            {
                var corners = new List<Picture>();
                foreach (var name in new[] { "grid", "page" })
                    foreach (var l in new[] { look, look.BlurOnly })
                        corners.Add(LiquidStage.Compose(bench, w, name, s, l).Crop(0, (int)(250 * s), (int)(230 * s), (int)(170 * s), s == 1 ? 2 : 1));
                Save(Picture.Beside([.. corners]), $"corner-refraction-and-blur-only-{100 * s:0}");
            }

            // Opening: the shader follows each moment's own shape.
            var moments = new[] { 0, 0.12, 0.3, 0.55, 0.8, 1 }.Select(o => { LiquidStage.Open(w, o); return LiquidStage.Compose(bench, w, "page", 1); }).ToArray();
            Save(Picture.Beside(moments[..3]), "opening-1");
            Save(Picture.Beside(moments[3..]), "opening-2");

            // What a picture costs the graphics card.
            LiquidStage.Open(w, 1);
            var costs = new List<object>();
            foreach (var s in new[] { 1.0, 2.0 })
            {
                var all = bench.Time(LiquidStage.Frame(w, s), look, LiquidStage.Background("mixed", s), 300);
                Console.WriteLine(FormattableString.Invariant($"panel {100 * s,3:0}%: {all:0.00} ms a picture"));
                costs.Add(new { Scale = s, Milliseconds = all });
            }

            // Other tabs in the same glass, with made-up data.
            var others = new List<(string, string, LiquidMeasure.Label)>();
            var home = w.TabHost.Children.Cast<UIElement>().ToArray();
            var made = Directory.CreateTempSubdirectory("qnotch-liquid-sheet-").FullName;
            foreach (var (tab, view) in new (string, UIElement)[] { ("ai", AiTab()), ("calculator", Sheet(made)) })
            {
                w.TabHost.Children.Clear();
                w.TabHost.Children.Add(view);
                for (var i = 0; i < 20; i++) { LiquidStage.Layout(w); Thread.Sleep(20); }
                foreach (var name in new[] { "mixed", "white", "page" })
                {
                    Save(LiquidStage.Compose(bench, w, name, 2), $"{tab}-{name}-200");
                    others.Add((tab, name, LiquidMeasure.Text(bench, w, name, 1).MinBy(t => t.Ratio / t.Least)!));
                }
            }
            w.TabHost.Children.Clear();
            foreach (var e in home) w.TabHost.Children.Add(e);

            LiquidStage.Open(w, 0);
            foreach (var s in new[] { 1.0, 2.0 })
                foreach (var name in new[] { "mixed", "white", "black", "page", "code", "grid" }) Save(Pill(name, s), $"pill-{name}-{100 * s:0}");
            Save(Picture.Beside(Pill("grid", 2), Pill("grid", 2, look.BlurOnly)), "pill-refraction-and-blur-only-200");
            LiquidStage.Glance(w, true);
            LiquidStage.Layout(w);
            foreach (var name in new[] { "mixed", "page" }) Save(Pill(name, 2), $"pill-glance-{name}-200");
            LiquidStage.Glance(w, false);

            // Numbers.
            var lenses = new List<object>();
            foreach (var s in new[] { 1.0, 1.5, 2.0 })
                foreach (var (shape, open) in new[] { ("panel", 1.0), ("pill", 0.0) })
                {
                    LiquidStage.Open(w, open);
                    foreach (var (kind, l) in new[] { ("refraction", look.LensOnly), ("blur-only", look.BlurOnly.LensOnly) })
                    {
                        var m = LiquidMeasure.Lens(bench, LiquidStage.Frame(w, s, l), l);
                        Console.WriteLine(FormattableString.Invariant($"{shape,-5} {100 * s,3:0}% {kind,-10} largest bend {m.Largest:0.0} px left, {m.LargestBottom:0.0} px bottom ({m.Largest / s:0.0} DIP); off the formula by {m.Error:0.00} px rms; {m.Middle:0.00} px in the middle"));
                        ok &= m.Error < 0.8 && m.Middle < 0.6 && (kind == "refraction" ? m.Largest / s > (open == 1 ? 25 : 5) : m.Largest < 0.6);
                        lenses.Add(new { Shape = shape, Scale = s, Kind = kind, m.Largest, m.LargestBottom, m.Error, m.Middle, m.Profile });
                    }
                }
            LiquidStage.Open(w, 1);
            // The material itself, without text: both glasses at the outline, just inside its line and in the body, over flat backgrounds.
            var material = new List<object>();
            foreach (var name in new[] { "black", "white", "gray", "cyan", "magenta", "gold" })
                foreach (var light in new[] { false, true })
                {
                    var f = LiquidStage.Frame(w, 1);
                    var bare = bench.Draw(f, look, LiquidStage.Background(name, 1), light);
                    string At(double x, double y) { var v = bare[x, y] * 255; return $"#{(int)v.X:X2}{(int)v.Y:X2}{(int)v.Z:X2}"; }
                    var (left, row, bottom) = (f.Surface.Box.Left, 200.0, f.Surface.Box.Bottom);
                    var probe = new { Background = name, Glass = light ? "light" : "dark", Outline = At(left, row), Inside2 = At(left + 2, row), Inside6 = At(left + 6, row), Body = At(left + 40, row), BodyTop = At(380, 4), BodyBottom = At(380, bottom - 24), Corner = At(left + 8, bottom - 8) };
                    Console.WriteLine($"material on {name,-8} {probe}");
                    material.Add(probe);
                }
            var contrasts = new List<object>();
            foreach (var (tab, name, worst) in others)
            {
                Console.WriteLine(FormattableString.Invariant($"{tab} on {name,-8} lowest contrast {worst.Ratio:0.00}:1 (\"{worst.Text}\", needs {worst.Least:0.0})"));
                ok &= worst.Ratio >= worst.Least;
                contrasts.Add(new { Shape = tab, Background = name, worst.Text, worst.Ratio, worst.Least });
            }
            foreach (var (shape, open) in new[] { ("home", 1.0), ("pill", 0.0) })
                foreach (var name in LiquidStage.Names)
                {
                    LiquidStage.Open(w, open);
                    var chosen = bench.IsBright(LiquidStage.Frame(w, 1), LiquidStage.Background(name, 1));
                    foreach (var light in new[] { chosen, !chosen }) // the other one shows there too, until the glass has turned
                    {
                        var worst = LiquidMeasure.Text(bench, w, name, 1, light).MinBy(t => t.Ratio / t.Least)!;
                        Console.WriteLine(FormattableString.Invariant($"{shape} on {name,-8} {(light ? "light" : "dark"),-5} {(light == chosen ? "chosen" : ""),-6} lowest contrast {worst.Ratio:0.00}:1 (\"{worst.Text}\", needs {worst.Least:0.0})"));
                        ok &= worst.Ratio >= worst.Least;
                        contrasts.Add(new { Shape = shape, Background = name, Glass = light ? "light" : "dark", Chosen = light == chosen, worst.Text, worst.Ratio, worst.Least });
                    }
                }
            File.WriteAllText(Path.Combine(folder, "measurement.json"), JsonSerializer.Serialize(new { bench.Driver, Passed = ok, look.Ior, look.Depth, look.Blur, Lens = lenses, Material = material, Cost = costs, Contrast = contrasts }, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")} on {bench.Driver}; pictures and measurement.json in {folder}");
        });
        return ok ? 0 : 1;
    }
}

/// <summary>What the drawn pixels say about the lens and the text.</summary>
internal static class LiquidMeasure
{
    public sealed record Bend(double Largest, double LargestBottom, double Error, double Middle, object[] Profile);

    /// <summary>A background whose color is its own position, so every glass pixel tells where its light came from. Compared with the formula along the left
    /// edge and the bottom edge.</summary>
    public static Bend Lens(LiquidBench bench, LiquidFrame f, LiquidLook look)
    {
        double s = f.Scale, span = 120 * s; // position to color: half a DIP a step or finer
        var box = f.Surface.Box;
        double left = box.Left, bottom = box.Bottom;
        var source = Picture.Make(f.Width + 2 * f.Left, f.Height + 40, (x, y) => new Vector3((float)((x - f.Left - left) / span), (float)((bottom - y) / span), 0));
        var drawn = bench.Draw(f, look, source);
        double row = Math.Max(2, Math.Round(bottom - Math.Max(f.Surface.Radius, f.Surface.Depth)) - 4), column = Math.Round(box.Left + box.Width / 2);
        double largest = 0, largestBottom = 0, squares = 0, middle = 0;
        var n = 0;
        var profile = new List<object>();
        var deep = (int)Math.Min(f.Surface.Depth + 12 * s, span * 0.9);
        for (var i = 2; i < deep; i++)
        {
            double x = Math.Floor(left) + i + 0.5, y = Math.Ceiling(bottom) - i - 0.5, inX = x - left, inY = bottom - y;
            double atX = drawn[x, row].X * span - inX, atY = drawn[column, y].Y * span - inY;
            double wantX = LiquidOptics.Bend(inX / s, f.Surface.Depth / s, f.Surface.Ior, f.Surface.Bend / s) * s, wantY = LiquidOptics.Bend(inY / s, f.Surface.Depth / s, f.Surface.Ior, f.Surface.Bend / s) * s;
            if (inX + wantX < span * 0.98) { largest = Math.Max(largest, atX); squares += (atX - wantX) * (atX - wantX); n++; }
            if (inY + wantY < span * 0.98) { largestBottom = Math.Max(largestBottom, atY); squares += (atY - wantY) * (atY - wantY); n++; }
            if (inX > f.Surface.Depth) middle = Math.Max(middle, Math.Max(Math.Abs(atX), Math.Abs(atY)));
            profile.Add(new { Inside = Math.Round(inX / s, 2), Left = Math.Round(atX / s, 2), Bottom = Math.Round(atY / s, 2), Formula = Math.Round(wantX / s, 2) });
        }
        return new(largest, largestBottom, Math.Sqrt(squares / n), middle, [.. profile]);
    }

    /// <summary>What is drawn outside the notch's own outline, or missing inside it: null when the glass is exactly the notch. The outline comes from the window itself, and
    /// only a soft shadow without any color may lie outside it.</summary>
    public static string? Outside(LiquidBench bench, NotchWindow w, LiquidFrame f)
    {
        var s = f.Scale;
        var parts = new List<(Rect Box, double Round, bool Open)> { (LiquidStage.Box(w, w.Surface), w.Surface.CornerRadius.BottomLeft, true) };
        if (w.Glance.Visibility == Visibility.Visible) parts.Add((LiquidStage.Box(w, w.Glance), w.Glance.CornerRadius.BottomLeft, false));
        double Inside(double x, double y) => parts.Max(p =>
        {
            var box = p.Open ? new Rect(p.Box.X, -200, p.Box.Width, p.Box.Bottom + 200) : p.Box;
            double hx = box.Width / 2, hy = box.Height / 2, r = Math.Min(p.Round, Math.Min(hx, hy)), dx = Math.Abs(x - box.X - hx) - hx + r, dy = Math.Abs(y - box.Y - hy) - hy + r;
            return r - Math.Sqrt(Math.Max(dx, 0) * Math.Max(dx, 0) + Math.Max(dy, 0) * Math.Max(dy, 0)) - Math.Min(Math.Max(dx, dy), 0);
        }) * s;
        var drawn = bench.Draw(f, LiquidLook.Standard, LiquidStage.Background("white", s));
        for (var y = 0; y < f.Height; y++)
            for (var x = 0; x < f.Width; x++)
            {
                var inside = Inside((x + 0.5) / s, (y + 0.5) / s);
                var (a, c) = (drawn.Alpha(x, y), drawn[x, y]);
                if (inside < -1 && (c.Length() > 0 || a > 0.25)) return FormattableString.Invariant($"glass {-inside / s:0.0} DIP outside the notch, at {x}, {y}: {c}, {a:0.00}");
                if (inside < -11 * s && a > 0) return FormattableString.Invariant($"a shadow {-inside / s:0.0} DIP away from the notch");
                if (inside > 1 && a < 1) return FormattableString.Invariant($"no glass {inside / s:0.0} DIP inside the notch, at {x}, {y}");
            }
        return null;
    }

    public sealed record Label(string Text, double Ratio, double Least);

    /// <summary>Every label against the pixels that are really under it: the same picture without the text. Text needs 4.5:1 and an icon 3:1.</summary>
    /// <param name="light">Light or dark glass; null: what the glass itself chooses there.</param>
    public static List<Label> Text(LiquidBench bench, NotchWindow w, string background, double scale, bool? light = null)
    {
        LiquidStage.Compose(bench, w, background, scale, null, light); // now the notch wears the look for it
        // Only what shows: a list's rows past its viewport are laid out outside the notch.
        Rect Seen(FrameworkElement e)
        {
            var box = LiquidStage.Box(w, e);
            for (var up = VisualTreeHelper.GetParent(e); up is not null; up = VisualTreeHelper.GetParent(up))
                if (up is ScrollContentPresenter port) box.Intersect(LiquidStage.Box(w, port));
            return box;
        }
        var root = w.PanelLayer.Visibility == Visibility.Visible ? (DependencyObject)w.PanelLayer : w.PillLayer;
        var labels = LiquidStage.Tree(root).OfType<TextBlock>().Where(t => t.ActualWidth > 0 && t.Text.Length > 0 && t.Foreground is SolidColorBrush && t.IsEnabled && Seen(t) is { IsEmpty: false, Height: > 2, Width: > 0 }).ToList();
        var colors = labels.ToDictionary(t => t, t => LiquidStage.Rgb(((SolidColorBrush)t.Foreground).Color));
        foreach (var t in labels) t.Opacity = 0;
        LiquidStage.Layout(w);
        var bare = LiquidStage.Compose(bench, w, background, scale, null, light);
        foreach (var t in labels) t.ClearValue(UIElement.OpacityProperty);
        LiquidStage.Layout(w);
        return [.. labels.Select(t =>
        {
            var box = Seen(t);
            var least = double.MaxValue;
            for (var y = box.Top + 1; y < box.Bottom - 1; y++)
                for (var x = box.Left; x < box.Right; x += 2) least = Math.Min(least, LiquidStage.Contrast(colors[t], bare[x * scale, y * scale]));
            var icon = t.Text.All(c => c is >= '\uE000' and <= '\uF8FF');
            return new Label(icon ? $"U+{(int)t.Text[0]:X4}" : t.Text, least, icon ? 3 : 4.5);
        })];
    }
}
