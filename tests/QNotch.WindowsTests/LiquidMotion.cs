using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QNotch.Core;
using QNotch.Interop;
using QNotch.Shell;
using QNotch.Shell.Diagnostics;
using QNotch.Theme;
using QNotch.Theme.Liquid;

/// <summary>
/// <c>--liquid-motion</c>: how fluid opening and closing really is, in numbers, with Liquid glass or in any bundled style without it (<c>--style</c>). It boots the real app in this process, opens and closes the panel through the
/// shell as a hover does (no keyboard, focus or pointer), and notes when each frame of the animation reaches Windows: WPF's own picture, and the glass under it.
/// <para>By default everything is made up and far outside every display: <c>--measure</c>'s boot (every module, demo data) and a generated picture in place of the
/// capture. With <c>--debug-control --data-dir &lt;folder&gt; --live</c> it is the normal app with that folder's settings on its real display, and the real capture. That app
/// turns its glass on while it starts, before this run could put a made-up picture there, so on a real display there is no run without <c>--live</c>: see
/// <see cref="Prepare"/>. No picture is read back, saved or logged in either.</para>
/// <para>WPF's frames are seen where WPF hands them to Windows: this process's own import of UpdateLayeredWindow is wrapped. One dot in the window's top left
/// corner carries the number of the layout pass it shows. All of that lives here; the app has nothing for it but <see cref="LiquidGlass.Shown"/>.</para>
/// </summary>
internal static partial class LiquidMotion
{
    /// <summary>One layout pass of the animation: the shape the whole frame should have.</summary>
    record struct Pass(long At, LiquidShape Shape, double Height);
    record struct Put(long At, int Pass);
    record struct Glassy(long At, LiquidShape Shape);
    record struct Act(string Kind, long At, long Until);

    static readonly List<Pass> Passes = [];
    static readonly ConcurrentQueue<Put> Puts = [];
    static readonly ConcurrentQueue<Glassy> Glasses = [];
    static readonly ConcurrentQueue<long> Blanks = [];
    static readonly List<Act> Acts = [];
    static string[] _args = [];
    static int _dwm, _code = 1;
    static nint _hwnd;
    static double _scale;
    static volatile bool _over;
    static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    static string? Value(string name) => Array.IndexOf(_args, name) is var i and >= 0 && i + 1 < _args.Length ? _args[i + 1] : null;
    static bool Flag(string name) => _args.Contains(name);
    static int Number(string name, int otherwise) => int.TryParse(Value(name), out var n) ? n : otherwise;

    public static int Run(string[] args)
    {
        _args = args;
        var real = Flag("--debug-control");
        var inside = Environment.GetEnvironmentVariable(Inside) is not null;
        if (inside) SetProcessDpiAwarenessContext(-4); // as the app's manifest says; before anything loads WPF
        if (Prepare(args, inside) is { } refusal) { Console.Error.WriteLine(refusal); return 4; }
        if (!inside) return Child(args, real);
        _dwm = Dwm();
        Console.WriteLine($"dwm.exe {_dwm}");
        Assembly.SetEntryAssembly(typeof(QNotch.App).Assembly);
        var thread = new Thread(() =>
        {
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, async () =>
            {
                try { await Drive(real); _code = 0; }
                catch (Exception ex) { Console.Error.WriteLine(ex); }
                finally { _over = true; Application.Current.Shutdown(); }
            });
            typeof(QNotch.App).Assembly.GetType("QNotch.Program")!.GetMethod("Main", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [args]);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Console.WriteLine($"dwm.exe {Dwm()} {(Dwm() == _dwm ? "as before" : "RESTARTED")}");
        return Dwm() == _dwm ? _code : 3;
    }

    /// <summary>The styles a run can wear: all that come with the app. An imported theme is drawn by the same code, but a run never reads one.</summary>
    static readonly string[] Measurable = [SurfaceStyles.Default, .. SurfaceStyles.BuiltIns];
    static readonly string[] MadeUpOnly = ["--plain", "--style", "--software"];

    const string Inside = "QNOTCH_LIQUID_MOTION";

    /// <summary>Before the app starts: takes the real capture away, unless this is a run that asked for it with <c>--live</c>, and says why a run may not start.</summary>
    /// <param name="inside">In the process that becomes the app, with the options <see cref="Child"/> added.</param>
    internal static string? Prepare(string[] args, bool inside)
    {
        var (real, live) = (args.Contains("--debug-control"), args.Contains("--live"));
        var app = DiagnosticOptions.Parse(args); // as the app will read them: an option without its value takes the next one
        var refusal =
            live && !real ? "--live needs --debug-control" :
            real && (app.DataDir is null || Path.GetFileName(app.DataDir).StartsWith("--")) ? "--debug-control needs --data-dir <folder>: never the user's own settings" :
            real && !live ? "--debug-control needs --live: the app on the real display captures it as soon as it starts. Leave both out for a made-up display" :
            args.Contains("--style") && !real && (app.Style is not { } style || !Measurable.Contains(style)) ? $"--style takes one of {string.Join(", ", Measurable)}" :
            !inside && args.Contains("--style") && args.Contains("--plain") ? "--plain is --style frost: give one of them" :
            real && Array.Find(MadeUpOnly, args.Contains) is { } only ? $"{only} is for the made-up display: with --debug-control the data folder says what the app wears" :
            app.Mode != (real ? DiagnosticMode.DebugControl : inside ? DiagnosticMode.Measure : DiagnosticMode.None) ? "another mode of the app, or an option without its value" : null;
        if (refusal is not null || !live) LiquidGlass.Open = (_, _, _, _, _) => throw new InvalidOperationException("no capture without --live");
        return refusal;
    }

    /// <summary>The app reads its options from the command line, and its runtime settings from the environment: a process of its own, with the app's.</summary>
    static int Child(string[] args, bool real)
    {
        var dir = real ? null : Path.Combine(Path.GetTempPath(), $"qnotch-motion-{Guid.NewGuid():N}");
        var data = dir is null ? Path.GetFullPath(Value("--data-dir")!) : Path.Combine(dir, "data");
        Directory.CreateDirectory(data);
        void Seed(string file, string json) { if (!File.Exists(Path.Combine(data, file))) File.WriteAllText(Path.Combine(data, file), json); }
        Seed("gamemode.json", "{\"AutoDetect\":false}"); // a game in front must not turn the notch into the game bar
        if (real) Seed("general.json", "{\"UpdateChecksChoiceMade\":true,\"CheckForUpdates\":false,\"Style\":\"liquid-glass\"}");
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        foreach (var a in dir is null ? args : [.. args, "--measure", dir, "--data-dir", data, "--appearance", "dark", .. args.Contains("--style") ? ["--plain"] : (string[])["--style", "frost"]]) start.ArgumentList.Add(a);
        start.Environment[Inside] = "1";
        start.Environment["QNOTCH_MEASURE_SECONDS"] = "600"; // longer than any run: this run ends the app itself
        start.Environment["QNOTCH_INSTANCE"] = "motion-" + Environment.ProcessId;
        start.Environment["DOTNET_TieredCompilation"] = "0";
        start.Environment["DOTNET_gcConcurrent"] = "0";
        try
        {
            using var child = Process.Start(start)!;
            child.WaitForExit();
            return child.ExitCode;
        }
        finally { try { if (dir is not null) Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    static async Task Drive(bool real)
    {
        var app = (QNotch.App)Application.Current;
        T Field<T>(string name) where T : class => (T)typeof(QNotch.App).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(app)!;
        var shell = Field<ShellController>("_shell");
        var w = (NotchWindow)typeof(ShellController).GetField("_w", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(shell)!;
        _hwnd = w.Hwnd;
        var style = real ? "its settings" : Value("--style")!;
        var plain = Flag("--plain"); // also with --style: that means the style itself, without Liquid glass
        Require(RenderOptions.ProcessRenderMode == RenderMode.Default, "the app does not let WPF use the graphics card");
        if (Flag("--software")) RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly; // what WPF falls back to by itself on a computer without one
        var card = Flag("--software") ? "software, as asked" : (RenderCapability.Tier >> 16) is var tier and > 0 ? $"graphics card (tier {tier})" : "software, the fallback";
        void Untouched() => Require(!plain || w.Liquid is null && w.LiquidHost is null && !w.IsLiquid && !CaptureExclusion.IsOn, "something of Liquid glass runs without it being asked for");
        (ThemeManager.TransparencyOffOverride, ThemeManager.ContrastOverride) = (false, false);

        // The display whose clock counts: --display, else the first one at 200%, else the main one.
        var displays = Monitors.List();
        var clock = Value("--display") is { } d ? displays[int.Parse(d) - 1] : displays.Find(m => m.Scale == 2) ?? displays[0];
        if (real) clock = Monitors.Find((w.ActiveDisplay?.Invoke() ?? displays.Find(m => m.Handle == w.MonitorHandle) ?? displays[0]).Device)!;
        var scale = real ? clock.Scale : double.TryParse(Value("--scale"), System.Globalization.CultureInfo.InvariantCulture, out var s) ? s : 2;
        _scale = scale;
        if (!real && !plain)
        {
            var (width, height) = ((int)(2560 * scale), (int)(1440 * scale));
            var (one, two) = (Screen(width, height, scale, 0), Screen(width, height, scale, 1));
            LiquidGlass.Open = (d3d, display, unseen, arrived, _) =>
                Dwm() == _dwm && unseen.All(CaptureExclusion.IsExcluded) ? Reel.Last = new Reel(d3d, display, arrived, one, two) : throw new InvalidOperationException("the notch is not left out of captures");
        }
        if (!real)
        {
            // A display of its own above the real one, so that the window has its real place on it. WPF draws nothing for a window that touches no display, so the
            // last row of pixels does: no part of the notch or the glass ever reaches down there, and it stays clear.
            var (wide, high) = ((int)(2560 * scale), (int)(1440 * scale));
            var top = clock.Bounds.Top + 1 - (int)Math.Round(NotchWindow.WinH * scale);
            var made = new MonitorInfo(7, new RECT { Left = clock.Bounds.Left, Top = top, Right = clock.Bounds.Left + wide, Bottom = top + high }, true, scale, "made up");
            w.ActiveDisplay = () => made;
            w.Offscreen = false;
            typeof(NotchWindow).GetField("<LiquidForbidden>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(w, false);
            w.Reposition();
            if (VisualTreeHelper.GetDpi(w).DpiScaleX != scale)
            {
                Rescale(w.Hwnd, (int)(96 * scale));
                w.Reposition();
            }
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); // it finds its place again after a change of scale
            Native.GetWindowRect(w.Hwnd, out var at);
            Require(at.Width == (int)(NotchWindow.WinW * scale) && displays.All(m => at.Right <= m.Bounds.Left || at.Left >= m.Bounds.Right || at.Top >= m.Bounds.Bottom || at.Bottom <= m.Bounds.Top + 1), "more than the window's clear last row is on a display");
            w.LiquidWanted = !plain;
        }
        Require(VisualTreeHelper.GetDpi(w).DpiScaleX == scale, $"the window has scale {VisualTreeHelper.GetDpi(w).DpiScaleX}, not {scale}");

        new Thread(() => Ticking(clock.Device)) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();
        await Task.Delay(Number("--warm-up", real ? 8000 : 17000)); // late modules, the idle prebuild of every tab, the trim after startup, and the 0.3 s --measure spins on this thread after 15 s to calibrate its clock
        Until(() => plain || LiquidStatus.Current.State == "on", $"the glass is not up: {LiquidStatus.Current.State}");

        Require(real || ReferenceEquals(ThemeManager.Style, style == SurfaceStyles.Default ? null : SurfaceStyles.BuiltIn(style)), $"the notch does not wear {style}");
        Untouched();
        HookPresent();
        var dot = new SolidColorBrush(Colors.Black);
        w.RootElement.UpdateLayout();
        ((Grid)w.RootElement).Children.Add(new Border { Width = 2, Height = 2, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Background = dot, IsHitTestVisible = false });
        w.RootElement.LayoutUpdated += (_, _) =>
        {
            var shape = w.LiquidNow(LiquidLook.Standard, scale, 0, 0, 1, 1).Surface;
            if (Passes.Count > 0 && Passes[^1].Shape == shape) return;
            dot.Color = Color.FromRgb((byte)Passes.Count, (byte)(Passes.Count >> 8), 0xA5);
            Passes.Add(new(Stopwatch.GetTimestamp(), shape, w.Surface.ActualHeight));
        };
        LiquidGlass.Shown = f => { Glasses.Enqueue(new(Stopwatch.GetTimestamp(), f.Surface)); if (Reel.Last is { } reel) reel.Echo = true; };

        Require(Motion.Enabled, "motion is off in Windows or in QNotch: nothing would move");
        async Task Do(string kind, Action what, int ms)
        {
            Require(Dwm() == _dwm, "dwm.exe restarted: stopped here");
            var now = Stopwatch.GetTimestamp();
            what();
            await Task.Delay(ms);
            Acts.Add(new(kind, now, Stopwatch.GetTimestamp()));
        }
        var times = Number("--times", 10);
        Reel.Moving = Flag("--video");
        await Task.Delay(300);
        for (var i = 0; i < times; i++)
        {
            await Do(i == 0 ? "first open" : "open", shell.OpenPanel, 700);
            await Do(i == 0 ? "first close" : "close", shell.ClosePanel, 700);
        }
        for (var i = 0; i < times; i++)
        {
            await Do("", shell.OpenPanel, 110);
            await Do("reversed close", shell.ClosePanel, 80);
            await Do("reversed open", shell.OpenPanel, 700);
            await Do("", shell.ClosePanel, 700);
        }
        var mode = real ? "the real capture" : "a generated picture, off screen";
        var name = $"{(plain ? $"style {style}, no liquid glass" : "liquid glass")}, drawn by {card}, {(plain ? "" : mode + (Flag("--video") ? ", moving" : ", still") + ", ")}{scale * 100:0}%, {times} times, clock {clock.Device} at {1000 / Period():0.0} Hz";
        Untouched();
        Report(name, style, card, plain);
        if (Value("--picture") is { } path && !real) { await Do("", shell.OpenPanel, 900); Save(w, path, scale); }
    }

    // ---------- the numbers ----------

    static double Period() { var b = Blanks.ToArray(); return b.Length < 3 ? double.NaN : Ms(b[^1] - b[0]) / (b.Length - 1); }

    static void Report(string name, string style, string card, bool plain)
    {
        var (puts, glasses, blanks) = (Puts.ToArray(), Glasses.ToArray(), Blanks.ToArray());
        Console.WriteLine(name);
        Console.WriteLine("                  |  WPF: frames  interval ms      held   raster ms    | glass: frames  stale   held  | first ms      | late ms      | apart DIP    | settled ms");
        Console.WriteLine("                  |                avg  p95   max         avg   max    |                              | WPF    glass  | avg    max   | avg    max   | avg");
        var all = new Dictionary<string, object>();
        foreach (var group in Acts.Where(a => a.Kind != "").GroupBy(a => a.Kind))
        {
            List<double> gaps = [], raster = [], late = [], apart = [], firstW = [], firstG = [], settled = [];
            int frames = 0, drawn = 0, stale = 0, held = 0, heldG = 0;
            foreach (var act in group)
            {
                var mine = Enumerable.Range(0, Passes.Count).Where(i => Passes[i].At >= act.At && Passes[i].At < act.Until).ToList();
                var later = mine.FindIndex(i => i > mine[0] && Ms(Passes[i].At - Passes[i - 1].At) > 200); // the pill's new width some time after the panel closed
                if (later > 0) mine.RemoveRange(later, mine.Count - later);
                if (mine.Count == 0) continue;
                var shown = puts.Where(p => p.At >= act.At && p.Pass >= mine[0] && p.Pass <= mine[^1]).DistinctBy(p => p.Pass).ToList();
                if (shown.Count == 0) continue;
                // Frames of the action before may still be under way when this one turns it around, and this one's when the next does.
                var end = shown[^1].At + Stopwatch.Frequency / 50;
                var glass = glasses.Where(g => g.At >= act.At && g.At <= end).ToList();
                frames += shown.Count;
                drawn += glass.Count;
                stale += glass.Count(g => !Passes.Any(p => p.At <= g.At && p.Shape == g.Shape));
                gaps.AddRange(shown.Zip(shown.Skip(1), (a, b) => Ms(b.At - a.At)));
                raster.AddRange(shown.Select(p => Ms(p.At - Passes[p.Pass].At)));
                firstW.Add(Ms(shown[0].At - act.At));
                if (glass.Find(g => mine.Any(i => Passes[i].Shape == g.Shape)) is { At: > 0 } one) firstG.Add(Ms(one.At - act.At));
                settled.Add(Ms(shown[^1].At - act.At));
                // What the display shows at each of its refreshes, from the first moved frame to the last.
                long last = -1, lastG = -1;
                foreach (var v in blanks.Where(b => b >= shown[0].At))
                {
                    var p = puts.Last(x => x.At <= v);
                    var g = glasses.LastOrDefault(x => x.At <= v);
                    if (p.Pass == last && v <= shown[^1].At) held++;
                    if (glass.Count > 0 && g.At == lastG && v <= glass[^1].At) heldG++;
                    (last, lastG) = (p.Pass, g.At);
                    if (p.Pass != shown[^1].Pass) late.Add(Ms(v - Passes[p.Pass].At));
                    if (g.At != 0 && !plain) apart.Add(Math.Abs(g.Shape.Box.Bottom - Passes[p.Pass].Shape.Box.Bottom) / _scale);
                    if (Flag("--trace") && apart.Count > 0 && apart[^1] > 3) Console.WriteLine(FormattableString.Invariant($"  {act.Kind}: {apart[^1]:0} DIP apart at {Ms(v - act.At):0.0} ms, WPF since {Ms(v - p.At):0.0} ms, glass since {Ms(v - g.At):0.0} ms"));
                    if (v > end) break;
                }
            }
            double Avg(List<double> l) => l.Count == 0 ? 0 : l.Average();
            double Max(List<double> l) => l.Count == 0 ? 0 : l.Max();
            double P95(List<double> l) => l.Count == 0 ? 0 : l.Order().ElementAt((int)(0.95 * (l.Count - 1)));
            double n = group.Count();
            Console.WriteLine(FormattableString.Invariant($"{group.Key,-17} | {frames / n,11:0.0}  {Avg(gaps),5:0.0} {P95(gaps),5:0.0} {Max(gaps),5:0.0}  {held / n,4:0.0}  {Avg(raster),6:0.0} {Max(raster),5:0.0}    | {drawn / n,13:0.0}  {stale / n,5:0.0}  {heldG / n,5:0.0}  | {Avg(firstW),5:0.0}  {Avg(firstG),5:0.0}  | {Avg(late),5:0.0}  {Max(late),5:0.0} | {Avg(apart),5:0.0}  {Max(apart),5:0.0} | {Avg(settled),5:0}"));
            all[group.Key] = new { actions = n, wpf_frames = frames / n, wpf_interval_avg_ms = Avg(gaps), wpf_interval_p95_ms = P95(gaps), wpf_interval_max_ms = Max(gaps), wpf_refreshes_held = held / n, raster_avg_ms = Avg(raster), raster_max_ms = Max(raster),
                glass_frames = drawn / n, glass_stale_shapes = stale / n, glass_refreshes_held = heldG / n, first_wpf_ms = Avg(firstW), first_glass_ms = Avg(firstG), late_avg_ms = Avg(late), late_max_ms = Max(late), apart_avg_dip = Avg(apart), apart_max_dip = Max(apart), settled_ms = Avg(settled) };
        }
        if (Value("--out") is { } path) File.WriteAllText(path, JsonSerializer.Serialize(new { run = name, style, liquid = !plain, drawn_by = card, refresh_ms = Period(), motion = all }, new JsonSerializerOptions { WriteIndented = true }));
        // The first four actions, and every one with a layout that WPF took long to show.
        bool Slow(Act a) => puts.Where(p => p.At >= a.At && p.At < a.Until).DistinctBy(p => p.Pass).Any(p => Passes[p.Pass].At >= a.At && Ms(p.At - Passes[p.Pass].At) > 100);
        if (Flag("--trace"))
            foreach (var act in Acts.Where(a => a.Kind != "").Where((a, i) => i < 4 || Slow(a)))
            {
                Console.WriteLine($"-- {act.Kind}");
                var lines = Enumerable.Range(0, Passes.Count).Select(i => (Passes[i].At, $"layout {i} {Passes[i].Height:0.0}")).Concat(puts.Select(p => (p.At, $"        WPF   {p.Pass}"))).Concat(glasses.Select(g => (g.At, $"                glass {g.Shape.Box.Bottom / _scale:0.0}"))).Concat(blanks.Select(b => (b, "                                 ------")));
                foreach (var (at, text) in lines.Where(l => l.Item1 >= act.At && l.Item1 < act.At + Stopwatch.Frequency / 2).OrderBy(l => l.Item1)) Console.WriteLine(FormattableString.Invariant($"{Ms(at - act.At),7:0.0} {text}"));
            }
    }

    /// <summary>The settled panel as WPF draws it: demo data only, for comparing two builds.</summary>
    static void Save(NotchWindow w, string path, double scale)
    {
        var target = new RenderTargetBitmap((int)(NotchWindow.WinW * scale), (int)(NotchWindow.WinH * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        target.Render(w.RootElement);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(target));
        using var file = File.Create(path);
        png.Save(file);
    }

    // ---------- the made-up display ----------

    static Picture Screen(int width, int height, double scale, int turn) => Picture.Make(width, height, (x, y) =>
    {
        double u = x / scale + turn * 5, v = y / scale;
        return new((float)(0.5 + 0.5 * Math.Sin(u / 37)), (float)(0.5 + 0.5 * Math.Sin((u + v) / 53)), u % 34 < 2 || v % 34 < 2 ? 1 : 0.3f);
    });

    /// <summary>Two pictures of a display, in graphics memory from the start, as a capture's are. A new one comes with the display's refresh: while something moves on
    /// it, and after the glass itself drew, which is a change of the display too.</summary>
    sealed unsafe class Reel : ILiquidSource
    {
        public static Reel? Last;
        public static volatile bool Moving;
        readonly Action _arrived;
        readonly LiquidDisplay _display;
        readonly (ComPointer Texture, ComPointer View)[] _all;
        volatile bool _news = true, _gone;
        public volatile bool Echo;
        int _at;
        public Reel(Direct3D d3d, LiquidDisplay display, Action arrived, params Picture[] pictures)
        {
            (_display, _arrived, Width, Height) = (display, arrived, pictures[0].Width, pictures[0].Height);
            Dirty = new(Width, Height);
            _all = [.. pictures.Select(p => { fixed (byte* b = p.Bgra) { var t = d3d.CreateTexture(p.Width, p.Height, Direct3D.Bgra8, target: false, b, p.Width * 4); return (t, d3d.CreateView(t)); } })];
        }
        public void Refreshed() { if (_gone || !(Moving || Echo)) return; Echo = false; _news = true; _arrived(); }
        public LiquidDisplay Display => _display;
        public int Width { get; }
        public int Height { get; }
        public float White => 0;
        public ComPointer? View => _all[_at].View;
        public bool HasNews => _news;
        public bool Ended => false;
        public DirtyAreas Dirty { get; }
        public bool Slow { get; set; }
        public bool Take() { _news = false; Dirty.Clear(); Dirty.Unknown(); if (Moving) _at ^= 1; return true; }
        public void Dispose() { _gone = true; foreach (var (t, v) in _all) { v.Dispose(); t.Dispose(); } }
    }

    // ---------- when things happen ----------

    static unsafe void Ticking(string device)
    {
        var open = new OpenAdapter();
        device.AsSpan().CopyTo(new Span<char>(open.Name, 32));
        if (D3DKMTOpenAdapterFromGdiDisplayName(&open) != 0) throw new InvalidOperationException("no vertical blank clock for " + device);
        var wait = new WaitBlank { Adapter = open.Adapter, Source = open.Source };
        while (!_over && D3DKMTWaitForVerticalBlankEvent(&wait) == 0) { Blanks.Enqueue(Stopwatch.GetTimestamp()); Reel.Last?.Refreshed(); }
    }

    static unsafe delegate* unmanaged[Stdcall]<nint, nint, nint*, nint*, nint, nint*, uint, void*, uint, int> _put;
    static unsafe delegate* unmanaged[Stdcall]<nint, PutInfo*, int> _putIndirect;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static unsafe int OnPut(nint hwnd, nint dst, nint* to, nint* size, nint src, nint* from, uint key, void* blend, uint flags)
    {
        var pass = hwnd == _hwnd && src != 0 ? Dot(src) : -1;
        var done = _put(hwnd, dst, to, size, src, from, key, blend, flags);
        if (pass >= 0) Puts.Enqueue(new(Stopwatch.GetTimestamp(), pass));
        return done;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static unsafe int OnPutIndirect(nint hwnd, PutInfo* info)
    {
        var pass = hwnd == _hwnd && info->Source != 0 ? Dot(info->Source) : -1;
        var done = _putIndirect(hwnd, info);
        if (pass >= 0) Puts.Enqueue(new(Stopwatch.GetTimestamp(), pass));
        return done;
    }

    /// <summary>The layout pass a frame of WPF shows, from its dot; -1 without one.</summary>
    static int Dot(nint dc) { var c = GetPixel(dc, 1, 1); return c != 0xFFFFFFFF && c >> 16 == 0xA5 ? (int)(c & 0xFFFF) : -1; }

    /// <summary>Wraps the two ways WPF's own renderer in this process hands a frame to Windows: an import, and a function it looked up and keeps in its data. Once
    /// the window is up, so that it has looked.</summary>
    static unsafe void HookPresent()
    {
        var at = Process.GetCurrentProcess().Modules.Cast<ProcessModule>().Single(m => m.ModuleName == "wpfgfx_cor3.dll").BaseAddress;
        var user = NativeLibrary.Load("user32.dll");
        nint put = NativeLibrary.GetExport(user, "UpdateLayeredWindow"), indirect = NativeLibrary.GetExport(user, "UpdateLayeredWindowIndirect");
        _put = (delegate* unmanaged[Stdcall]<nint, nint, nint*, nint*, nint, nint*, uint, void*, uint, int>)put;
        _putIndirect = (delegate* unmanaged[Stdcall]<nint, PutInfo*, int>)indirect;
        var pe = (byte*)at + *(int*)((byte*)at + 0x3C);
        var found = 0;
        for (var i = 0; i < *(ushort*)(pe + 6); i++)
        {
            var section = pe + 24 + *(ushort*)(pe + 20) + i * 40;
            if ((*(uint*)(section + 36) & 0x20000000) != 0) continue; // code
            for (nint* p = (nint*)((byte*)at + *(uint*)(section + 12)), end = p + *(uint*)(section + 8) / 8; p < end; p++)
            {
                if (*p != put && *p != indirect) continue;
                var with = *p == put ? (nint)(delegate* unmanaged[Stdcall]<nint, nint, nint*, nint*, nint, nint*, uint, void*, uint, int>)&OnPut : (nint)(delegate* unmanaged[Stdcall]<nint, PutInfo*, int>)&OnPutIndirect;
                Require(VirtualProtect((nint)p, 8, 4, out var was), "WPF's functions cannot be wrapped");
                *p = with;
                VirtualProtect((nint)p, 8, was, out _);
                found++;
            }
        }
        Require(found > 0, "this WPF shows its frames in another way");
    }

    /// <summary>What Windows sends a window that comes onto a display with another scale, for a computer that has none with this one.</summary>
    static unsafe void Rescale(nint hwnd, int dpi)
    {
        Native.GetWindowRect(hwnd, out var r);
        SendMessageW(hwnd, 0x2E0, dpi | dpi << 16, (nint)(&r));
    }

    static void Until(Func<bool> done, string otherwise)
    {
        var until = Environment.TickCount64 + 8000;
        while (!done()) { Require(Environment.TickCount64 < until, otherwise); Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); Thread.Sleep(10); }
    }

    static int Dwm() => Process.GetProcessesByName("dwm").Select(p => p.Id).DefaultIfEmpty().Min();
    static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    [StructLayout(LayoutKind.Sequential)] struct PutInfo { public uint Size; public nint Target; public nint To, Extent; public nint Source; public nint From; public uint Key; public nint Blend; public uint Flags; public nint Dirty; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] unsafe struct OpenAdapter { public fixed char Name[32]; public uint Adapter; public long Luid; public uint Source; }
    [StructLayout(LayoutKind.Sequential)] struct WaitBlank { public uint Adapter, Device, Source; }
    [LibraryImport("gdi32.dll")] private static partial uint GetPixel(nint dc, int x, int y);
    [LibraryImport("gdi32.dll")] private static unsafe partial int D3DKMTOpenAdapterFromGdiDisplayName(OpenAdapter* open);
    [LibraryImport("gdi32.dll")] private static unsafe partial int D3DKMTWaitForVerticalBlankEvent(WaitBlank* wait);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool VirtualProtect(nint at, nint size, uint protect, out uint was);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetProcessDpiAwarenessContext(nint context);
    [LibraryImport("user32.dll")] private static partial nint SendMessageW(nint hwnd, uint msg, nint wParam, nint lParam);
}
