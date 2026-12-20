using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using QNotch.Interop;
using QNotch.Core;
using QNotch.Shell;
using QNotch.Theme;
using QNotch.Theme.Liquid;

/// <summary>
/// <c>--liquid-window</c>: the running glass from end to end, with its thread, swap chain and window under a real notch window, but with a made-up display in place
/// of the screen capture. Both windows stay far outside every display and never take the focus, so nothing is seen or captured. It does use Windows'
/// compositor, so it watches dwm.exe and stops at once if that restarts.
/// </summary>
internal static partial class LiquidWindowRun
{
    static int _dwm;

    public static int Run()
    {
        _dwm = Dwm();
        Console.WriteLine($"dwm.exe {_dwm}");
        var open = LiquidGlass.Open;
        var background = (Picture?)null;
        var blank = false;
        (ThemeManager.TransparencyOffOverride, ThemeManager.ContrastOverride) = (false, false);
        LiquidEvidence.OnStage(w =>
        {
            w.DressLiquid(false); // the running glass does that itself
            background = LiquidStage.Background("mixed", w.Scale);
            // Larger than any window's place on the made-up display: the window's real place is far outside, so it sees this picture's left edge.
            LiquidGlass.Open = (d3d, display, unseen, arrived, _) =>
            {
                Require(unseen.Count == 2 && unseen.All(CaptureExclusion.IsExcluded), "the capture would start with the notch in it");
                return MadeUp.Last = new MadeUp(d3d, display, arrived, background.Width, background.Height, blank ? null : background);
            };
            w.InitHandle();
            CaptureExclusion.Cover(w);
            w.Reposition();
            w.Show();
            Settle(1500);
            var off = Idle(3000);
            Require(RenderOptions.ProcessRenderMode == RenderMode.Default, "WPF may not use the graphics card before the glass is on");
            w.LiquidWanted = true;
            Until(() => LiquidStatus.Current.State == "on", "no picture comes up");
            var glass = w.Liquid!;
            var host = w.LiquidHost!.Hwnd;
            Require(w.IsLiquid && IsUnder(w, host), "the glass is not straight under the notch, on its rectangle");
            Require(RenderOptions.ProcessRenderMode == RenderMode.Default, "the glass changes what WPF draws with");
            Step("a picture is up, the notch wears the liquid look");

            int Drawn() => Volatile.Read(ref glass.Drawn);
            int During(Action what, int ms) { Settle(150); var was = Drawn(); what(); Settle(ms); return Drawn() - was; }
            var still = Drawn();
            Settle(1500); // past the notch taking on its new colors
            var on = Idle(3000);
            Require(Drawn() == still, "a still display is drawn again");
            Console.WriteLine(FormattableString.Invariant($"  idle for 3 s: 0 pictures, {on:0.00}% of one core in the whole process ({off:0.00}% before the glass)"));
            Picture Dot(int x, int y) { var b = MadeUp.Last!.Now; var p = new Picture(b.Width, b.Height, [.. b.Bgra]); p.Bgra[(y * p.Width + x) * 4 + 1] ^= 0x7F; return p; }
            var frame = w.LiquidNow(LiquidLook.Standard, w.Scale, 0, 0, 1, 1);
            Require(During(() => MadeUp.Last!.Post(Dot(5, MadeUp.Last.Height - 3)), 300) == 0, "a change far from the glass is drawn");
            Require(During(() => MadeUp.Last!.Post(new Picture(background.Width, background.Height, [.. MadeUp.Last.Now.Bgra])), 300) == 0, "the same picture again is drawn: the glass would keep itself busy");
            Require(During(() => MadeUp.Last!.Post(Dot(0, 10)), 300) == 1, "a change behind the glass is not drawn once");
            Require(During(() => MadeUp.Last!.Post(Dot(5, MadeUp.Last.Height - 5), [new(5, MadeUp.Last.Height - 5, 6, MadeUp.Last.Height - 4)]), 300) == 0, "a change that Windows says is far from the glass is drawn");
            Require(During(() => MadeUp.Last!.Post(Dot(0, 14), [new(0, 14, 1, 15)]), 300) == 1, "a change that Windows says is behind the glass is not drawn once");
            Step("it draws when what is behind it changes, and only then");

            var opening = During(() => w.SetOpen(true), 700);
            Require(opening > 5 && w.Surface.ActualHeight == NotchWindow.PanelH && During(() => { }, 500) == 0, $"opening drew {opening} pictures, or it does not stop");
            var closing = During(() => w.SetOpen(false), 700);
            Require(closing > 5 && During(() => { }, 500) == 0 && IsUnder(w, host), $"closing drew {closing} pictures, or it does not stop");
            Require(!Hooked(w), "at rest the notch still follows WPF's frames");
            Step($"it follows the notch: {opening} pictures to open, {closing} to close, then none");
            Motion(w, glass);
            Step("each picture has a shape the panel was laid out in, after WPF had its turn, and a slow first layout makes no jump");

            // Out of sight: no capture. The picture comes back with the notch.
            foreach (var (name, hide, show) in new (string, Action, Action)[] { ("cloaked", () => w.Cloak(true), () => w.Cloak(false)), ("hidden", w.Hide, w.Show) })
            {
                var last = MadeUp.Last!;
                blank = true;
                hide();
                Require(!w.IsLiquid && !Native.IsWindowVisible(host), $"{name}: the glass stays when the notch is out of sight");
                Until(() => last.Disposed && !glass.Holds, $"{name}: the capture goes on, or its picture stays");
                show();
                Until(() => MadeUp.Last != last, $"{name}: the capture does not come back");
                Settle(300);
                Require(!glass.Holds && !w.IsLiquid && !Native.IsWindowVisible(host), $"{name}: the glass is back before it has a new picture");
                blank = false;
                MadeUp.Last!.Post(background);
                Until(() => w.IsLiquid, $"{name}: the new picture does not show");
                Require(IsUnder(w, host), $"{name}: the glass is not back under the notch");
            }
            Step("no capture while the notch is cloaked or hidden, and nothing of the old picture after it");

            // The display changes under it, and the graphics device goes away.
            var old = MadeUp.Last!;
            blank = true;
            old.End();
            Until(() => MadeUp.Last != old && old.Disposed, "a display that changed is not captured again");
            Settle(100);
            Require(!glass.Holds && !w.IsLiquid && !Native.IsWindowVisible(host), "the picture of the old display stays");
            blank = false;
            MadeUp.Last!.Post(background);
            Until(() => w.IsLiquid, "the changed display does not show");
            old = MadeUp.Last!;
            old.Lost = true;
            old.Post(Dot(0, 12));
            Until(() => MadeUp.Last != old && LiquidStatus.Current.State == "on" && w.IsLiquid, "a lost graphics device is not made again");
            Step("it starts over after a display change and a lost graphics device");

            w.EnterGameBar();
            Require(w.Liquid is null && !w.IsLiquid && !CaptureExclusion.IsOn && MadeUp.Last!.Disposed, "the game bar keeps the glass");
            Require(RenderOptions.ProcessRenderMode == RenderMode.Default, "the game bar changes what WPF draws with");
            w.ExitGameBar();
            Until(() => LiquidStatus.Current.State == "on", "the glass does not come back after the game bar");
            w.LiquidWanted = false;
            Require(MadeUp.Last!.Disposed && w.LiquidHost is null && !CaptureExclusion.IsOn && !w.IsLiquid && RenderOptions.ProcessRenderMode == RenderMode.Default, "off, something of the glass stays");
            Step("the game bar and the switch take all of it away");
        });
        LiquidGlass.Open = open;
        (ThemeManager.TransparencyOffOverride, ThemeManager.ContrastOverride) = (null, null);
        Console.WriteLine($"PASS; dwm.exe {Dwm()} as before");
        return 0;
    }

    static bool Hooked(NotchWindow w)
    {
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static;
        var context = typeof(CompositionTarget).Assembly.GetType("System.Windows.Media.MediaContext")!;
        return ((Delegate?)context.GetField("Rendering", any)!.GetValue(context.GetMethod("From", any)!.Invoke(null, [Dispatcher.CurrentDispatcher])))?.GetInvocationList().Any(d => d.Target == w) == true;
    }

    /// <summary>Opening, turning around and closing, while the display changes all the time: what the glass shows, and when. <c>--liquid-motion</c> has the numbers of
    /// the whole app; these are the rules behind them.</summary>
    static void Motion(NotchWindow w, LiquidGlass glass)
    {
        var gate = new Lock();
        var turn = 0; // WPF's frames so far
        var last = TimeSpan.Zero;
        var laid = new List<(LiquidShape Shape, double Height, int Turn)>();
        var wrong = new List<string>();
        var slow = 0;
        LiquidShape? shown = null;
        void Turn(object? s, EventArgs e)
        {
            if (((RenderingEventArgs)e).RenderingTime == last) return;
            last = ((RenderingEventArgs)e).RenderingTime;
            lock (gate) turn++;
            if (w.IsAnimating) MadeUp.Last!.Post(new Picture(MadeUp.Last.Width, MadeUp.Last.Height, [.. MadeUp.Last.Now.Bgra]));
        }
        void Laid(object? s, EventArgs e)
        {
            var shape = w.LiquidNow(LiquidLook.Standard, w.Scale, 0, 0, 1, 1).Surface;
            lock (gate)
            {
                if (laid.Count > 0 && laid[^1].Shape == shape) return;
                laid.Add((shape, w.Surface.ActualHeight, turn));
            }
            if (slow > 0) { Thread.Sleep(slow); slow = 0; }
        }
        Laid(null, EventArgs.Empty);
        var children = w.RootElement is System.Windows.Controls.Panel root ? root.Children.Count : 0;
        CompositionTarget.Rendering += Turn;
        w.RootElement.LayoutUpdated += Laid;
        LiquidGlass.Shown = f =>
        {
            lock (gate)
            {
                shown = f.Surface;
                var had = laid.Where(l => l.Shape == f.Surface).ToList(); // more than one where the panel swings past its height and back
                if (had.Count == 0) wrong.Add($"a shape no layout had, {f.Surface.Box.Bottom:0} high");
                else if (had[0] != laid[0] && had.All(l => l.Turn >= turn)) wrong.Add($"{f.Surface.Box.Bottom:0} high before WPF's next frame");
            }
        };
        try
        {
            foreach (var (what, open, ms) in new[] { ("opening", true, 700), ("closing", false, 700), ("opening", true, 100), ("turning around", false, 60), ("turning around again", true, 700), ("closing", false, 700) })
            {
                var compared = Volatile.Read(ref glass.Compared);
                w.SetOpen(open);
                var until = Environment.TickCount64 + ms;
                var during = 0;
                while (Environment.TickCount64 < until) { Settle(5); if (w.IsAnimating) during = Volatile.Read(ref glass.Compared) - compared; }
                lock (gate) Require(wrong.Count == 0, $"{what}, the glass shows {wrong.Count} wrong shapes: {string.Join("; ", wrong.Take(4))}");
                if (ms == 700) Until(() => { lock (gate) return shown == laid[^1].Shape; }, $"after {what}, the glass keeps another shape than the panel");
                Require(during <= 4, $"{what}, the next shape waited {during} times for the graphics card's word on a picture");
            }
            lock (gate) laid.RemoveRange(0, laid.Count - 1);
            slow = 80;
            w.SetOpen(true);
            Settle(700);
            Require(laid.Count > 5 && laid[2].Height < 230 && w.Surface.ActualHeight == NotchWindow.PanelH, $"after a first layout of 80 ms the panel jumps from {laid[1].Height:0} to {laid[2].Height:0}");
            w.SetOpen(false);
            Settle(700);
            Require(w.RootElement is not System.Windows.Controls.Panel after || after.Children.Count == children, "something stays in the window after the animation");
        }
        finally
        {
            LiquidGlass.Shown = null;
            CompositionTarget.Rendering -= Turn;
            w.RootElement.LayoutUpdated -= Laid;
        }
    }

    /// <summary><c>--liquid-capture-setup</c>: the real capture's objects for the main display, made and thrown away. It never starts, so no picture is taken.</summary>
    public static int CaptureSetup()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var monitor = MonitorFromPoint(0, 1);
                using var d3d = new Direct3D();
                using var capture = new ScreenCapture(d3d, new LiquidDisplay(monitor, default, System.Windows.Forms.Screen.PrimaryScreen!.DeviceName, 0), [], () => { }, default, start: false);
                // 24H2 and later: the interfaces really take what they are asked for, the slow pace and the way back too.
                var fast = capture.Tuning;
                capture.Slow = true;
                var slow = capture.Tuning;
                capture.Slow = false;
                if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100))
                    Require(fast.Reports && Math.Abs(fast.Ms - 1000 / 60.0) < 0.01 && slow.Ms == ScreenCapture.SlowMs && capture.Tuning == fast, $"the capture's pace or its report of what changed is not set: {fast}, slow {slow}, then {capture.Tuning}");
                Console.WriteLine($"  reports what changed: {fast.Reports}; at least {fast.Ms:0.00} ms between two pictures, {slow.Ms:0.00} ms when quiet");
                Require(capture is { Width: > 0, Height: > 0, View: null, HasNews: false }, "the capture has no size, or a picture");
                Console.WriteLine(FormattableString.Invariant($"PASS {capture.Width} x {capture.Height}, {(capture.White > 0 ? $"HDR, SDR white {capture.White:0.00}" : "SDR")}; nothing was captured"));
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new InvalidOperationException("The capture could not be set up", failure);
        return 0;
    }

    static bool IsUnder(NotchWindow w, nint host)
    {
        Native.GetWindowRect(w.Hwnd, out var a);
        Native.GetWindowRect(host, out var b);
        return Native.IsWindowVisible(host) && a.Equals(b) && a.Right < -5000 && GetWindow(w.Hwnd, 2) == host;
    }

    static void Step(string what) { Require(Dwm() == _dwm, "dwm.exe restarted: stopped here"); Console.WriteLine("ok " + what); }

    static int Dwm() => Process.GetProcessesByName("dwm").Select(p => p.Id).DefaultIfEmpty().Min();

    static void Settle(int ms) { var until = Environment.TickCount64 + ms; while (Environment.TickCount64 < until) { Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); Thread.Sleep(10); } }

    /// <summary>A quiet message loop, with no polling: the share of one core the process takes.</summary>
    static double Idle(int ms)
    {
        var me = Process.GetCurrentProcess();
        me.Refresh();
        var cpu = me.TotalProcessorTime;
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
        me.Refresh();
        return (me.TotalProcessorTime - cpu).TotalMilliseconds / ms * 100;
    }

    static void Until(Func<bool> done, string otherwise)
    {
        var until = Environment.TickCount64 + 8000;
        while (!done())
        {
            Require(Environment.TickCount64 < until, $"{otherwise} ({LiquidStatus.Current.State})");
            Require(Dwm() == _dwm, "dwm.exe restarted: stopped here");
            Settle(20);
        }
    }

    static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    [LibraryImport("user32.dll")] private static partial nint GetWindow(nint hwnd, int cmd);
    [LibraryImport("user32.dll")] private static partial nint MonitorFromPoint(long point, int flags);
}
