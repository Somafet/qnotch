using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QNotch.Core;
using QNotch.Interop;
using QNotch.Shell;
using QNotch.Theme;
using QNotch.Theme.Liquid;

/// <summary>The notch moves and is drawn the same way in every style (spec/ui-conventions.md, Motion), and only Liquid glass ever captures.</summary>
internal static class NotchMotionChecks
{
    /// <summary>The time of an animation, at several refresh rates. No window.</summary>
    public static void Clock()
    {
        foreach (var hz in new uint[] { 30, 60, 75, 120, 144, 240 })
        {
            var step = Monitors.RefreshAt(hz);
            Require(Math.Abs(step.TotalSeconds * hz - 1) < 1e-3, $"a refresh at {hz} Hz is {step}");
            var start = TimeSpan.FromSeconds(1000);
            List<double> Run(params double[] frames)
            {
                var clock = new FrameClock();
                clock.Restart(step);
                return [.. frames.Select(f => clock.At(start + f * step) / step.TotalMilliseconds)];
            }
            void Is(List<double> got, double[] want, string what) => Require(got.Zip(want, (a, b) => Math.Abs(a - b)).Max() < 0.01, $"{hz} Hz, {what}: {string.Join(", ", got.Select(g => g.ToString("0.00")))} refreshes");
            Is(Run(0, 1, 2, 3), [1, 2, 3, 4], "even frames");
            Is(Run(0, 5, 6, 7), [1, 2, 3, 4], "a slow first layout makes the movement jump");
            Is(Run(0, 1, 4, 5), [1, 2, 5, 6], "a later frame that is missing slows the movement down");
            // A display behind the fastest one: WPF's frames can come more often than its refreshes.
            Is(Run(0, 0.5, 1, 1.5), [1, 1.5, 2, 2.5], "frames between two refreshes");
            var turned = new FrameClock();
            turned.Restart(step);
            for (var i = 0; i < 5; i++) turned.At(start + i * step);
            turned.Restart(step);
            Require(Math.Abs(turned.At(start + 5 * step) / step.TotalMilliseconds - 1) < 0.01, $"{hz} Hz: turned around, the movement does not begin one refresh in");
        }
        foreach (var odd in new uint[] { 0, 1, 5000 }) Require(Monitors.RefreshAt(odd) == Monitors.RefreshAt(60), $"\"{odd} Hz\" is believed");
        // Nothing in the app takes the graphics card away from WPF, for a style, a capture or at the start.
        var source = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../..", "src/QNotch"));
        var own = Directory.GetFiles(source, "*.cs", SearchOption.AllDirectories).Where(f => Path.GetRelativePath(source, f).Split(Path.DirectorySeparatorChar)[0] is not ("obj" or "bin")).ToList();
        Require(own.Count > 100, $"the app's source is not in {source}");
        foreach (var file in own)
            Require(!File.ReadLines(file).Any(l => l.Split("//")[0] is var code && (code.Contains("ProcessRenderMode") || code.Contains("SoftwareOnly"))), $"{Path.GetFileName(file)} chooses WPF's renderer");
        Require(Monitors.RefreshOf(0) is { TotalMilliseconds: >= 1 and <= 50 }, "the display's refresh is not read");
    }

    /// <summary>A real notch window far outside every display, in every kind of style, with the setting for Liquid glass off as it is by default. Needs the app's styles.</summary>
    public static void Styles()
    {
        var (open, capture, windows) = (LiquidGlass.Open, CaptureExclusion.IsOn, Motion.WindowsOverride);
        var opened = 0;
        LiquidGlass.Open = (_, _, _, _, _) => { opened++; throw new InvalidOperationException("check: no capture here"); };
        CaptureExclusion.Set(false);
        ThemeManager.Apply(new GeneralSettings { Theme = ThemeChoice.Dark });
        (ThemeManager.TransparencyOffOverride, ThemeManager.ContrastOverride) = (false, false);
        Motion.WindowsOverride = true; // a build server has Windows' animations off, and then nothing would move
        Motion.Refresh(userReduce: false);
        // An imported theme, as Custom and a collection have them, is one ThemeFile more: here Midnight's, see-through.
        var imported = SurfaceStyles.BuiltIn("midnight") with { Opacity = 70 };
        var w = new NotchWindow { Offscreen = true };
        try
        {
            LiquidStage.Fill(w);
            w.InitHandle();
            CaptureExclusion.Cover(w);
            w.Reposition();
            w.Show();
            Settle(300);
            var runs = new List<(string Name, ThemeFile? Theme, Action On, Action Off)> { ("default", null, () => { }, () => { }) };
            runs.AddRange(SurfaceStyles.BuiltIns.Select(id => (id, (ThemeFile?)SurfaceStyles.BuiltIn(id), (Action)(() => { }), (Action)(() => { }))));
            runs.Add(("imported", imported, () => { }, () => { }));
            runs.Add(("frost without transparency", SurfaceStyles.BuiltIn("frost"), () => ThemeManager.TransparencyOffOverride = true, () => ThemeManager.TransparencyOffOverride = false));
            runs.Add(("frost in a contrast theme", SurfaceStyles.BuiltIn("frost"), () => ThemeManager.ContrastOverride = true, () => ThemeManager.ContrastOverride = false));
            foreach (var (name, theme, on, off) in runs)
            {
                on();
                ThemeManager.SetStyle(theme);
                Settle(50);
                Moves(w, name);
                off();
            }
            // Liquid glass that cannot run, on the same window: the same movement, and nothing of it left.
            if (ScreenCapture.OsSupported)
            {
                ThemeManager.SetStyle(SurfaceStyles.BuiltIn("frost"));
                Require(opened == 0, "a style captures the display without Liquid glass being on");
                w.LiquidWanted = true;
                Until(() => LiquidStatus.Current.State == "failed", "the made-up failure is not reported");
                Moves(w, "frost after Liquid glass failed");
                w.LiquidWanted = false;
                opened = 0;
            }
            Corners(w);
            Reduced(w);
            Require(opened == 0, "a style captures the display without Liquid glass being on");
        }
        finally
        {
            w.Close();
            LiquidGlass.Open = open;
            CaptureExclusion.Set(capture);
            (ThemeManager.TransparencyOffOverride, ThemeManager.ContrastOverride) = (null, null);
            ThemeManager.SetStyle(null);
            Motion.WindowsOverride = windows;
            Motion.Refresh(userReduce: false);
        }
    }

    /// <summary>What fills a tab to its edges, as cards do while Home is scrolled, ends at the panel's round corners: at rest and on the way there.</summary>
    static void Corners(NotchWindow w)
    {
        ThemeManager.SetStyle(null);
        w.SetOpen(true, animate: false);
        var filling = new Border { Background = Brushes.Magenta };
        w.TabHost.Children.Add(filling);
        Panel.SetZIndex(filling, 100);
        var apply = typeof(NotchWindow).GetMethod("Apply", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        try
        {
            foreach (var open in new[] { 0.5, 0.75, 0.9, 1.02, 1.0 })
                foreach (var scale in new[] { VisualTreeHelper.GetDpi(w).DpiScaleX, 2.0 })
                {
                    apply.Invoke(w, [open]);
                    w.UpdateLayout();
                    var what = FormattableString.Invariant($"the panel at {open}, drawn at {scale}");
                    int wide = (int)(w.RootElement.ActualWidth * scale), high = (int)(w.RootElement.ActualHeight * scale);
                    var target = new RenderTargetBitmap(wide, high, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                    target.Render(w.RootElement);
                    var pixels = new byte[wide * high * 4];
                    target.CopyPixels(pixels, wide * 4, 0);
                    var box = w.Surface.TransformToAncestor(w.RootElement).TransformBounds(new Rect(w.Surface.RenderSize));
                    var r = w.Surface.CornerRadius.BottomLeft;
                    var content = 0;
                    for (var y = 0; y < high; y++)
                        for (var x = 0; x < wide; x++)
                        {
                            // How far the pixel's middle is inside the outline, in pixels; only the lower corners are round.
                            double px = (x + 0.5) / scale, py = (y + 0.5) / scale, side = Math.Min(px - box.Left, box.Right - px), below = box.Bottom - py;
                            var inside = (side < r && below < r ? r - Math.Sqrt((r - side) * (r - side) + (r - below) * (r - below)) : Math.Min(side, below)) * scale;
                            var i = (y * wide + x) * 4;
                            if (inside < -1) Require(pixels[i + 3] == 0, $"{what}: something is outside the notch, at {px:0.0}, {py:0.0}");
                            else if (pixels[i + 2] > 200 && pixels[i + 1] < 40)
                            {
                                content++;
                                Require(inside > 0, $"{what}: a tab covers the notch's outline, at {px:0.0}, {py:0.0}");
                            }
                        }
                    // It is not cut away either: 712 x 321, without the two corners and the outline.
                    if (open == 1) Require(content > 711 * 320 * scale * scale - 200 * scale * scale, $"{what}: the tab is cut too far: {content} pixels");
                }
        }
        finally
        {
            w.TabHost.Children.Remove(filling);
            w.SetOpen(false, animate: false);
            Settle(20);
        }
    }

    /// <summary>Opens, turns around twice and closes. The movement goes by WPF's frames, starts without a jump and ends with nothing running.</summary>
    static void Moves(NotchWindow w, string name)
    {
        var root = (Panel)w.RootElement;
        var children = root.Children.Count;
        var heights = new List<double>();
        TimeSpan last = default;
        var slow = 0;
        void Frame(object? s, EventArgs e)
        {
            if (((RenderingEventArgs)e).RenderingTime == last) return;
            last = ((RenderingEventArgs)e).RenderingTime;
            if (w.IsAnimating) Require(root.Children.Count == children + 1, $"{name}: no visible change in every frame of the movement");
        }
        void Laid(object? s, EventArgs e)
        {
            if (heights.Count > 0 && heights[^1] == w.Surface.ActualHeight) return;
            heights.Add(w.Surface.ActualHeight);
            if (slow > 0) { Thread.Sleep(slow); slow = 0; }
        }
        Require(Motion.Enabled, $"{name}: motion is off, so nothing would move");
        root.LayoutUpdated += Laid;
        try
        {
            heights.Add(w.Surface.ActualHeight);
            slow = 80; // a first layout as long as a third of the whole movement
            w.SetOpen(true);
            CompositionTarget.Rendering += Frame; // after the window's own, so it sees what that did
            Until(() => !w.IsAnimating, $"{name}: opening never ends");
            CompositionTarget.Rendering -= Frame;
            Require(heights.Count > 4 && heights[2] < 230 && w.Surface.ActualHeight == NotchWindow.PanelH, $"{name}: after a slow first layout the panel jumps: {string.Join(", ", heights.Take(4).Select(h => h.ToString("0")))}");
            w.SetOpen(false);
            Until(() => w.Surface.ActualHeight < 300, $"{name}: closing does not move");
            var before = w.Surface.ActualHeight;
            w.SetOpen(true);
            Require(w.IsAnimating && Math.Abs(w.Surface.Height - before) < 120, $"{name}: turning around jumps from {before:0} to {w.Surface.Height:0}");
            Until(() => !w.IsAnimating, $"{name}: turned around, it never ends");
            w.SetOpen(false);
            Until(() => !w.IsAnimating, $"{name}: closing never ends");
            w.SetTucked(true);
            Until(() => w.Surface.ActualHeight == NotchWindow.TuckH, $"{name}: the pill does not tuck");
            w.SetTucked(false);
            Until(() => w.Surface.ActualHeight == NotchWindow.PillH, $"{name}: the pill does not come back");
        }
        finally { CompositionTarget.Rendering -= Frame; root.LayoutUpdated -= Laid; }
        // The height rounds to the pill's some frames before the tuck ends: a slow computer needs a while for those. It has to end by itself, and stay ended.
        Until(() => root.Children.Count == children && !Hooked(w), $"{name}: something of the movement stays at rest");
        Settle(50);
        Require(root.Children.Count == children && !Hooked(w), $"{name}: something of the movement starts again at rest");
        Require(RenderOptions.ProcessRenderMode == RenderMode.Default && HwndSource.FromHwnd(w.Hwnd)!.CompositionTarget.RenderMode == RenderMode.Default, $"{name}: WPF may not use the graphics card");
        Require(w.Liquid is null && w.LiquidHost is null && !w.IsLiquid && !CaptureExclusion.IsOn && !CaptureExclusion.IsExcluded(w.Hwnd), $"{name}: something of Liquid glass runs");
    }

    /// <summary>With reduced motion, QNotch's own or Windows', the shape changes at once, in no frames of its own.</summary>
    static void Reduced(NotchWindow w)
    {
        foreach (var (reduce, windows, who) in new[] { (true, true, "reduced motion"), (false, false, "Windows' animations off") })
        {
            Motion.WindowsOverride = windows;
            Motion.Refresh(reduce);
            w.SetOpen(true);
            Require(!w.IsAnimating && !Hooked(w) && w.Surface.Height == NotchWindow.PanelH, $"with {who} the panel still moves");
            w.SetOpen(false);
            Require(!w.IsAnimating && !Hooked(w) && w.Surface.Height == NotchWindow.PillH, $"with {who} the pill still moves");
        }
        Settle(200);
    }

    /// <summary>The window is still called for every frame, which keeps WPF drawing all the time.</summary>
    static bool Hooked(NotchWindow w)
    {
        var context = typeof(CompositionTarget).Assembly.GetType("System.Windows.Media.MediaContext")!;
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static;
        var current = context.GetMethod("From", any)!.Invoke(null, [Dispatcher.CurrentDispatcher]);
        return ((Delegate?)context.GetField("Rendering", any)!.GetValue(current))?.GetInvocationList().Any(d => d.Target == w) == true;
    }

    static void Settle(int ms) { var until = Environment.TickCount64 + ms; while (Environment.TickCount64 < until) Turn(); }
    static void Until(Func<bool> done, string otherwise) { var until = Environment.TickCount64 + LiquidChecks.LongMs; while (!done()) { Require(Environment.TickCount64 < until, otherwise); Turn(); } }
    static void Turn() { Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); Thread.Sleep(2); }
    static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
