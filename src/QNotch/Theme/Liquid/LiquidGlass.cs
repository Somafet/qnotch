using System.Windows;
using QNotch.Core;

namespace QNotch.Theme.Liquid;

/// <summary>
/// The running liquid glass: one thread that waits for a new picture of the display or a new shape of the notch, and draws then. It sleeps in between;
/// there is no timer and no render loop. It also decides whether the glass is light or dark, from one yes or no of the graphics card. The thread owns everything of Direct3D and the capture, so a slow graphics driver never holds up the notch.
/// The notch window says what to draw (<see cref="Move"/>) and whether to capture at all (<see cref="Run"/>); <c>report</c> tells it how it goes.
/// <para>A picture belongs to one turn. Each pause, resume and display change begins another, and so does a capture that ended. The turn's token is cancelled
/// then: its capture stops or never starts, its picture leaves the window, and what it still had to report no longer counts.</para>
/// </summary>
internal sealed class LiquidGlass : IDisposable
{
    /// <summary>At most about 60 pictures a second for a busy display. A change of shape never waits.</summary>
    const int FrameMs = 15;
    /// <summary>While the notch moves, every shape is drawn from the newest picture anyway. Comparing one in between would only make the next shape wait for the
    /// graphics card's answer, so that comes once no new shape has come for this long.</summary>
    const int MovingMs = 25;
    /// <summary>After so many pictures in a row without a change behind the glass, about a second of them, they may come less often.</summary>
    internal const int QuietFrames = 60;
    /// <summary>How long turning from dark to light glass takes, or back.</summary>
    internal const int TurnMs = 180;
    const int Tries = 3, StableMs = 30_000, AgainMs = 500;

    readonly nint _hwnd;
    readonly IReadOnlyList<nint> _unseen;
    readonly Action<bool, string?, CancellationToken> _report;
    readonly Action<bool, CancellationToken> _toned;
    readonly AutoResetEvent _wake = new(false);
    readonly Lock _gate = new();
    readonly Thread _thread;
    LiquidFrame? _frame;
    LiquidDisplay? _display;
    bool _run;
    CancellationTokenSource _turn = new();
    /// <summary>The turn the glass's thread works on. Only that thread uses it.</summary>
    CancellationTokenSource? _mine;
    volatile bool _quit;

    /// <summary>Opens the display's picture. Checks put a made-up display or a failure here, so none of them captures the screen. The token is the turn's: no
    /// capture may start once it is cancelled.</summary>
    internal static Func<Direct3D, LiquidDisplay, IReadOnlyList<nint>, Action, CancellationToken, ILiquidSource> Open =
        (d3d, display, unseen, arrived, wanted) => new ScreenCapture(d3d, display, unseen, arrived, wanted);
    /// <summary>How long a capture may take to give its first picture. Windows gives one at once, also of a still display.</summary>
    internal static int FirstMs = 5000;
    /// <summary>A shape was just shown: for measuring a run of the checks, null in the app. Called on the glass's thread.</summary>
    internal static Action<LiquidFrame>? Shown;
    /// <summary>Pictures drawn so far (checks: a still display draws none).</summary>
    internal int Drawn;
    /// <summary>How often the graphics card was asked whether a picture differs (for checks).</summary>
    internal int Compared;
    /// <summary>For how long Windows' word on what changed is enough. Microsoft does not say how it counts pictures it left out, so a picture after that is
    /// compared whatever it says: a change that was not reported shows at the latest then. No timer: without a new picture nothing is compared.</summary>
    internal static int SureMs = 1000;
    /// <summary>The glass asks at most this often whether it should be light or dark, so nothing behind it can make it flicker. After the last change it asks once more.</summary>
    internal static int ToneMs = 400;
    /// <summary>The window holds a picture of the display now (for checks).</summary>
    internal volatile bool Holds;

    /// <param name="hwnd">The window to show the glass in.</param>
    /// <param name="unseen">The notch's windows, which no captured picture may contain.</param>
    /// <param name="report">Called on the glass's thread. True: a picture is up. False: there is none, for now without a code, for good with one. A report without a
    /// code counts only while its token is not cancelled.</param>
    /// <param name="toned">Called on the glass's thread before the first picture is up, and halfway through every turn after it. True: the glass is light now, so what is
    /// on it has to be dark. It counts only while its token is not cancelled.</param>
    public LiquidGlass(nint hwnd, IReadOnlyList<nint> unseen, Action<bool, string?, CancellationToken> report, Action<bool, CancellationToken> toned)
    {
        (_hwnd, _unseen, _report, _toned) = (hwnd, unseen, report, toned);
        _thread = new Thread(Work) { IsBackground = true, Name = "Liquid glass" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    /// <summary>Draw with Windows' software renderer, as on a computer without a graphics card (checks only).</summary>
    internal static bool Software;

    /// <summary>The notch's shape and place. Costs nothing when neither changed.</summary>
    /// <returns>True when it is on another display now: the picture that may be up is not of this one.</returns>
    public bool Move(LiquidFrame frame, LiquidDisplay display)
    {
        CancellationTokenSource? over = null;
        bool run;
        lock (_gate)
        {
            if (frame == _frame && display == _display) return false;
            if (display != _display) (over, _turn) = (_turn, new());
            (_frame, _display, run) = (frame, display, _run);
        }
        over?.Cancel();
        if (run) _wake.Set();
        return over is not null;
    }

    /// <summary>On: capture and draw, from a first picture of its own. Off: the capture ends at once, and one that waits to start never does.</summary>
    public void Run(bool on)
    {
        CancellationTokenSource over;
        lock (_gate)
        {
            if (_run == on) return;
            (_run, over, _turn) = (on, _turn, new());
        }
        over.Cancel();
        _wake.Set();
    }

    public void Dispose()
    {
        _quit = true;
        CancellationTokenSource over;
        lock (_gate) over = _turn;
        over.Cancel();
        _wake.Set();
        // The window must outlive what shows in it. A stuck driver must not take the notch along.
        if (!_thread.Join(2000)) Log.Warn("Liquid glass did not stop in time");
    }

    void Work()
    {
        for (var tries = 1; !_quit; tries++)
        {
            var since = Environment.TickCount64;
            lock (_gate) _mine = _turn;
            try { Session(); return; }
            catch (LiquidUnavailableException ex) { Log.Warn($"Liquid glass: {ex.Message}"); _report(false, ex.Code, default); return; }
            catch (Exception ex)
            {
                // A lost graphics device or a display that just went away: start over, a few times. What the notch has asked for since gets tries of its own.
                if (!Renew() || Environment.TickCount64 - since > StableMs) tries = 1;
                Log.Warn($"Liquid glass stopped (0x{ex.HResult:X8} {ex.GetType().Name})");
                if (tries >= Tries) { _report(false, "failed", default); return; }
                _report(false, null, _mine!.Token);
                for (var left = 400 * tries; left > 0 && !_quit; left -= 50) Thread.Sleep(50);
            }
        }
    }

    /// <summary>The thread's own turn is over: begins another. False when the notch did so already.</summary>
    bool Renew()
    {
        var over = _mine!;
        lock (_gate)
        {
            if (_turn != over) { _mine = _turn; return false; }
            _mine = _turn = new();
        }
        over.Cancel();
        return true;
    }

    void Session()
    {
        using var d3d = new Direct3D(Software);
        using var renderer = new LiquidRenderer(d3d);
        using var sink = new LiquidSink(d3d, _hwnd);
        ILiquidSource? capture = null;
        LiquidFrame? drawn = null;
        // When the last picture was taken, when the capture started, when another may, and by when the first picture has to be there (0: none is waited for).
        long taken = 0, started = 0, again = 0, due = 0;
        // When the glass last was seen to show what is behind it, and the pictures since then without a change there.
        long sure = 0;
        long shaped = 0; // when the last shape came
        var quiet = 0;
        // Light or dark glass (null: not decided in this turn), whether that may be out of date, where and when it was asked, and what the notch was told.
        bool? light = null, told = null;
        var unsure = true;
        Rect judged = default;
        long asked = 0, turned = 0;
        float shade = 0, before = 0;
        var (wait, up) = (Timeout.Infinite, false);

        // The capture ends first. Then its picture leaves the window, so nothing of it shows before the next capture's first one.
        void Drop()
        {
            capture?.Dispose();
            (capture, drawn, up) = (null, null, false);
            (light, told, unsure) = (null, null, true);
            sink.Clear();
            Holds = false;
        }

        bool Turning() => light is { } l && shade != (l ? 1 : 0);
        void Within(int ms) => wait = wait == Timeout.Infinite ? ms : Math.Min(wait, ms);

        try
        {
            for (var first = true; ; first = false)
            {
                if (!first) _wake.WaitOne(wait);
                wait = Timeout.Infinite;
                if (_quit) return;
                LiquidFrame? frame;
                LiquidDisplay? display;
                bool run;
                CancellationTokenSource turn;
                lock (_gate) (frame, display, run, turn) = (_frame, _display, _run, _turn);
                if (turn != _mine) { Drop(); (_mine, again, due) = (turn, 0, 0); }
                if (!run || frame is null || display is null) continue;
                var now = Environment.TickCount64;
                if (capture is { Ended: true })
                {
                    // Usually Windows reports the display change at the same time, which begins a turn of its own; if it did so too early, look again in a moment.
                    Drop();
                    again = started + AgainMs;
                    if (!Renew()) { (again, due) = (0, 0); _wake.Set(); continue; }
                    _report(false, null, _mine.Token);
                    turn = _mine;
                }
                if (capture is null)
                {
                    if (now < again) { wait = (int)(again - now); continue; }
                    try { capture = Open(d3d, display, _unseen, () => _wake.Set(), turn.Token); }
                    catch (OperationCanceledException) when (turn.IsCancellationRequested) { continue; }
                    started = now = Environment.TickCount64;
                    if (due == 0) due = now + FirstMs;
                }
                if (turn.IsCancellationRequested) continue; // whoever did that wakes this thread

                var moved = frame != drawn;
                if (moved) (quiet, capture.Slow, shaped) = (0, false, now); // first: what is behind its new place comes at the full rate
                var changed = false;
                if (capture.HasNews)
                {
                    var rest = Math.Max(FrameMs - (now - taken), drawn is null ? 0 : MovingMs - (now - shaped));
                    if (moved || rest <= 0)
                    {
                        taken = now;
                        // A picture is always taken, so the next shape is drawn from the newest one, but only looked at when something under this shape may have changed.
                        if (!capture.Take()) { }
                        else if (moved) unsure = true;
                        else
                        {
                            if (now - sure >= SureMs || capture.Dirty.Touches(frame.Watched(LiquidLook.Standard, capture.Width, capture.Height)))
                            {
                                Interlocked.Increment(ref Compared);
                                changed = renderer.Changed(frame, LiquidLook.Standard, capture.View!, capture.Width, capture.Height, capture.White);
                                sure = now;
                            }
                            if (changed) (quiet, capture.Slow, unsure) = (0, false, true);
                            else if (++quiet >= QuietFrames) capture.Slow = true;
                        }
                    }
                    else Within((int)rest);
                }
                if (capture.Ended) { _wake.Set(); continue; } // the newest picture had another size

                // Light or dark: asked at once for another place of another height (the notch opens or closes), and otherwise once it rests.
                var part = frame.Judge();
                part.Offset(frame.Left, frame.Top);
                unsure |= part != judged;
                var ask = unsure && (light is null || part.Height != judged.Height);
                if (unsure && !ask && drawn is not null)
                {
                    var left = (int)Math.Max(ToneMs - (now - asked), MovingMs - (now - shaped));
                    if (left <= 0) ask = true; else Within(left);
                }
                if (!(moved || changed || ask || Turning())) continue;
                if (capture.View is not { } view) // nothing was drawn yet, so this is still the move to the first shape
                {
                    if (now >= due) throw new TimeoutException("No picture of the display came");
                    Within((int)(due - now));
                    continue;
                }
                if (ask)
                {
                    var limit = LiquidOptics.LightFrom + (light is { } is_ ? is_ ? -LiquidOptics.Steady : LiquidOptics.Steady : 0);
                    var bright = renderer.IsBright(frame, limit, view, capture.Width, capture.Height, capture.White);
                    (asked, judged, unsure) = (now, part, bright is null);
                    if (bright is null) Within(ToneMs);
                    var next = bright ?? light ?? false;
                    if (light is null) (shade, turned) = (next ? 1 : 0, now - TurnMs); // the first picture has nothing to turn from
                    else if (next != light) (before, turned) = (shade, now);
                    light = next;
                }
                var turning = Turning();
                if (turning)
                {
                    var t = Math.Clamp((now - turned) / (float)TurnMs, 0, 1);
                    float to = light == true ? 1 : 0;
                    shade = t < 1 ? before + (to - before) * t * t * (3 - 2 * t) : to;
                    if (Turning()) Within(FrameMs);
                }
                if (light is { } now_ && told != now_ && shade >= 0.5f == now_) { told = now_; _toned(now_, turn.Token); }
                if (!(moved || changed || turning || drawn is null)) continue;
                Holds = true;
                sink.Draw(frame, target => renderer.Draw(frame, LiquidLook.Standard, view, capture.Width, capture.Height, capture.White, shade, target));
                (drawn, sure) = (frame, now);
                Interlocked.Increment(ref Drawn);
                Shown?.Invoke(frame);
                if (!up) { (up, due) = (true, 0); _report(true, null, turn.Token); }
            }
        }
        finally { capture?.Dispose(); Holds = false; }
    }
}

/// <summary>A window's swap chain: it shows what is drawn, with everything around the glass clear.</summary>
internal sealed class LiquidSink : IDisposable
{
    readonly Direct3D _d3d;
    readonly ComPointer _chain, _device, _shown;
    int _width = 8, _height = 8;
    bool _drawn;

    public LiquidSink(Direct3D d3d, nint hwnd)
    {
        _d3d = d3d;
        _chain = d3d.CreateSwapChain(_width, _height);
        (_device, _shown) = d3d.Show(_chain, hwnd);
    }

    public void Draw(LiquidFrame frame, Action<ComPointer> draw)
    {
        if (_width != frame.Width || _height != frame.Height)
        {
            Direct3D.Resize(_chain, frame.Width, frame.Height);
            (_width, _height) = (frame.Width, frame.Height);
        }
        _drawn = true;
        Present(draw);
    }

    /// <summary>Shows nothing in place of what was drawn.</summary>
    public void Clear()
    {
        if (!_drawn) return;
        _drawn = false;
        Present(_d3d.Clear);
    }

    void Present(Action<ComPointer> draw)
    {
        using (var buffer = _d3d.BackBuffer(_chain))
        using (var target = _d3d.CreateTarget(buffer)) draw(target);
        Direct3D.Present(_chain);
    }

    public void Dispose()
    {
        _shown.Dispose();
        _device.Dispose();
        _chain.Dispose();
    }
}
