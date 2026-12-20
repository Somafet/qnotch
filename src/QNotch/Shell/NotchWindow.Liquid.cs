using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using QNotch.Core;
using QNotch.Interop;
using QNotch.Theme;
using QNotch.Theme.Liquid;

namespace QNotch.Shell;

/// <summary>
/// The glass of the style Liquid Glass (spec/themes.md, Liquid Glass (Windows)). With any other style nothing here runs: no window, capture, hook or
/// per-frame call. On, the glass lives in <see cref="Theme.Liquid.LiquidHost"/>, a window straight under this one, and follows the surface and the glance
/// strip in the frames that already change them. How the notch moves and what WPF draws with are the same with and without it
/// (<c>NotchWindow.Motion.cs</c>). The style's dark colors keep showing until the first picture is up, and come back whole whenever the glass cannot be
/// there; <c>App</c> puts Frost's in their place while it cannot run at all.
/// </summary>
public partial class NotchWindow
{
    const int WM_WINDOWPOSCHANGED = 0x47, SWP_NOSIZE = 1, SWP_NOMOVE = 2;

    LiquidGlass? _liquid;
    LiquidHost? _liquidHost;
    HwndSourceHook? _liquidHook;
    bool _liquidWanted, _liquidUp, _liquidHides, _liquidClear, _liquidLight;
    string? _liquidFailed;
    int _displayChanges;
    bool _follows, _shapeChanges;
    TimeSpan _followed, _atRest;
    int _frames;
    (LiquidFrame, LiquidDisplay)? _laidOut;

    /// <summary>Snapshots, smoke runs and measurements never capture the screen, whatever is asked for.</summary>
    internal bool LiquidForbidden { get; init; }

    /// <summary>The style Liquid Glass is selected. Choosing it again tries again after a failure. The checks and the motion runs set it on their own, with
    /// Frost under it.</summary>
    internal bool LiquidWanted
    {
        get => _liquidWanted;
        set
        {
            if (_liquidWanted == value) return;
            (_liquidWanted, _liquidFailed) = (value, null);
            UpdateLiquid();
        }
    }

    /// <summary>Makes the glass's window and starts the glass. Checks put failures here.</summary>
    internal static Func<nint, LiquidHost> MakeLiquidHost = above => new LiquidHost(above);
    internal static Func<nint, IReadOnlyList<nint>, Action<bool, string?, CancellationToken>, Action<bool, CancellationToken>, LiquidGlass> MakeLiquid = (hwnd, unseen, report, toned) => new LiquidGlass(hwnd, unseen, report, toned);

    /// <summary>The window of the glass, while there is one (for checks).</summary>
    internal LiquidHost? LiquidHost => _liquidHost;
    internal LiquidGlass? Liquid => _liquid;
    /// <summary>This window wears the clear look now (for checks).</summary>
    internal bool IsLiquid => _liquidClear;
    /// <summary>The glass is light, and what is on it dark (for checks).</summary>
    internal bool IsLiquidLight => _liquidLight;

    /// <summary>The glass goes by the saved style from now on, and Frost stands in for the style's colors where the glass cannot show.</summary>
    internal void FollowLiquidStyle(GeneralSettings settings, SurfaceStyles styles)
    {
        void Choose(object? s, PropertyChangedEventArgs e) { if (e.PropertyName == nameof(GeneralSettings.Style)) LiquidWanted = settings.Style == SurfaceStyles.LiquidId; }
        void StandIn(object? s, PropertyChangedEventArgs e) => styles.FrostStandsIn = LiquidStatus.Current.IsFallback;
        settings.PropertyChanged += Choose;
        LiquidStatus.Current.PropertyChanged += StandIn;
        Closed += (_, _) => { settings.PropertyChanged -= Choose; LiquidStatus.Current.PropertyChanged -= StandIn; };
        LiquidWanted = settings.Style == SurfaceStyles.LiquidId;
    }

    void InitLiquid()
    {
        ThemeManager.StyleChanged += UpdateLiquid;
        IsVisibleChanged += (_, _) => RunLiquid();
        Glance.IsVisibleChanged += (_, _) => SyncLiquid();
        Closed += (_, _) =>
        {
            ThemeManager.StyleChanged -= UpdateLiquid;
            _liquidWanted = false;
            DropLiquid(closing: true);
        };
    }

    /// <summary>Why the glass does not show, or null: the first reason that holds, in the order of the contract.</summary>
    internal string? LiquidBlocked()
    {
        if (!_liquidWanted) return "off";
        if (ThemeManager.Style is not { } style || !(ReferenceEquals(style, SurfaceStyles.Liquid) || ReferenceEquals(style, SurfaceStyles.BuiltIn("frost")))) return "style"; // Frost: it stands in
        if (!ScreenCapture.OsSupported) return "os";
        if (LiquidForbidden) return "diagnostic";
        if (_liquidFailed is { } code) return code;
        if (ThemeManager.TransparencyIsOff) return "transparency";
        if (ThemeManager.ContrastIsOn) return "contrast";
        return _gameBar ? "game-bar" : null;
    }

    /// <summary>Starts or ends the glass: after a change of the setting, the style or Windows' colors, and on entering or leaving the game bar.</summary>
    void UpdateLiquid()
    {
        if (_hwnd == 0) return;
        var reason = LiquidBlocked();
        if (reason is not null) DropLiquid(closing: false);
        else if (_liquid is null)
        {
            try { StartLiquid(); }
            catch (Exception ex)
            {
                Log.Warn($"Liquid glass could not start (0x{ex.HResult:X8})");
                _liquidFailed = reason = "failed";
                DropLiquid(closing: false);
            }
        }
        LiquidStatus.Current.State = reason ?? (_liquidUp ? "on" : "starting");
    }

    /// <summary>Windows changed its displays: the capture starts over, and a failure may have been the old arrangement's.</summary>
    void LiquidDisplaysChanged()
    {
        _displayChanges++;
        if (_liquidFailed != "failed") return;
        _liquidFailed = null;
        UpdateLiquid();
    }

    /// <summary>Every window of the notch leaves the screen's captures first. Then the glass's window, under this one, and its thread.</summary>
    void StartLiquid()
    {
        _liquidHides = true; // first, so that a failure anywhere below undoes it
        CaptureExclusion.Require(true);
        _liquidHost = MakeLiquidHost(_hwnd);
        _liquidHost.Cloak(IsCloaked);
        new WindowInteropHelper(this).Owner = _liquidHost.Hwnd;
        _liquidHook = (nint _, int msg, nint _, nint l, ref bool _) =>
        {
            if (msg != WM_WINDOWPOSCHANGED) return 0;
            // While the notch opens or closes, only another place or size (WINDOWPOS.flags): a mere change of order must not put a shape between two frames.
            if (!_animating || (Marshal.ReadInt32(l, 2 * nint.Size + 16) & (SWP_NOSIZE | SWP_NOMOVE)) != (SWP_NOSIZE | SWP_NOMOVE)) PlaceLiquid();
            _liquidHost?.Follow(); // after that: on another display the old picture goes before its window does
            return 0;
        };
        _src.AddHook(_liquidHook);
        LiquidGlass? made = null;
        // A report takes its way through the dispatcher. By then the notch may have hidden or moved on, and the picture it tells of is gone.
        made = _liquid = MakeLiquid(_liquidHost.Hwnd, [_hwnd, _liquidHost.Hwnd], (up, code, turn) =>
            Dispatcher.BeginInvoke(() => { if (_liquid == made && (code is not null || !turn.IsCancellationRequested)) LiquidReported(up, code); }),
            (light, turn) => Dispatcher.BeginInvoke(() => { if (_liquid == made && !turn.IsCancellationRequested) LiquidToned(light); }));
        RunLiquid();
    }

    void LiquidReported(bool up, string? code)
    {
        if (code is not null) { _liquidFailed = code; UpdateLiquid(); return; }
        if (_liquidUp == up) return;
        _liquidUp = up;
        _liquidHost!.Wanted = up;
        DressLiquid(up);
        LiquidStatus.Current.State = up ? "on" : "starting";
        Log.Info($"Liquid glass {(up ? "on" : "waits")}");
    }

    /// <summary>Takes the glass and its window away; this window gets its former owner back first and wears the style's dark colors again.</summary>
    void DropLiquid(bool closing)
    {
        if (!_liquidHides) return;
        try
        {
            _liquidUp = false;
            DressLiquid(false);
            if (_liquidHook is not null) _src.RemoveHook(_liquidHook);
            _liquidHook = null;
            // WPF's own owner again. While the window closes, the host hands it back itself.
            if (!closing && _liquidHost is { } host && new WindowInteropHelper(this) is { } me && me.Owner == host.Hwnd) me.Owner = 0;
            _liquid?.Dispose();
            _liquidHost?.Dispose();
        }
        finally
        {
            (_liquid, _liquidHost) = (null, null);
            // Last: no capture runs any more, and the setting decides again.
            _liquidHides = false;
            CaptureExclusion.Require(false);
            StopFollowing();
        }
        Log.Info("Liquid glass off");
    }

    /// <summary>Captures only while the notch is there to see. Out of sight the picture goes at once: the notch comes back in the style's dark colors, until there is a new one.</summary>
    void RunLiquid()
    {
        if (_liquid is null) return;
        PlaceLiquid();
        var run = IsVisible && !IsCloaked;
        _liquid.Run(run);
        if (!run) LiquidReported(false, null);
    }

    /// <summary>The clear look in place of the style's opaque one, and back. It has no light of a glass style, as the glass has its own.</summary>
    internal void DressLiquid(bool on)
    {
        if (_liquidClear == on) return;
        _liquidClear = on;
        ThemeManager.WearClear(this, on ? ClearLook : null);
    }

    /// <summary>The glass is light or dark now, so what is on it has to be the opposite.</summary>
    internal void LiquidToned(bool light)
    {
        if (_liquidLight == light) return;
        _liquidLight = light;
        if (_liquidClear) ThemeManager.WearClear(this, ClearLook);
    }

    ResourceDictionary ClearLook => _liquidLight ? LiquidPalette.OnLight : LiquidPalette.OnDark;

    /// <summary>A shape changes: <see cref="ClampShift"/> (each open or close frame, a size change, a placement) and the tuck's frames. The glass's window
    /// shows what is drawn at once. WPF lays this frame out first, and keeps two frames under way: the one it lays out now is on the display when it asks for
    /// the next but one. So the glass gets its shape then, in step with the content, and never one from between two layouts.</summary>
    void SyncLiquid()
    {
        if (_liquid is null) return;
        if (!IsVisible) { PlaceLiquid(); return; } // nothing to be in step with
        _shapeChanges = true;
        if (_follows) return;
        _follows = true;
        CompositionTarget.Rendering += OnFollow;
    }

    void OnFollow(object? s, EventArgs e) => FollowLiquid(((RenderingEventArgs)e).RenderingTime);

    /// <summary>WPF asks for its next frame. An animation calls this before it sets that one, as the shape of the last is gone then.</summary>
    void FollowLiquid(TimeSpan frame)
    {
        if (!_follows || frame == _followed) return;
        var waits = OneWaits(frame);
        _followed = frame;
        if (_laidOut is { } before) MoveLiquid(before);
        _laidOut = _shapeChanges ? LiquidHere() : null;
        _shapeChanges = false;
        if (!waits && _laidOut is { } last) { MoveLiquid(last); _laidOut = null; }
        if (_laidOut is null && !_animating && !_tuckAnimating) StopFollowing();
    }

    void StopFollowing()
    {
        if (_follows) CompositionTarget.Rendering -= OnFollow;
        (_follows, _shapeChanges, _laidOut, _frames) = (false, false, null, 0);
    }

    /// <summary>Whether the frame before this one still waits to be shown. WPF's time for a frame is when it expects to show it: from rest simply now, then the
    /// display's next refresh, and a later one as soon as a frame waits. One does at the latest after a few frames, and from then on always.</summary>
    bool OneWaits(TimeSpan frame)
    {
        if (_frames > 3) return true;
        var ahead = frame - Stopwatch.GetElapsedTime(0);
        if (_frames++ == 0) _atRest = ahead;
        else if (ahead - _atRest > Refresh) _frames = 4;
        return _frames > 3;
    }

    /// <summary>Puts the glass onto the surface's and the glance strip's shapes as they were last laid out, without waiting for WPF.</summary>
    void PlaceLiquid()
    {
        if (LiquidHere() is not { } now) return;
        (_shapeChanges, _laidOut) = (false, null);
        MoveLiquid(now);
    }

    (LiquidFrame, LiquidDisplay)? LiquidHere() => _liquid is null || _mon.Handle == 0 || !Native.GetWindowRect(_hwnd, out var r) ? null
        : (LiquidNow(LiquidLook.Standard, VisualTreeHelper.GetDpi(this).DpiScaleX, r.Left - _mon.Bounds.Left, r.Top - _mon.Bounds.Top, r.Width, r.Height),
            new LiquidDisplay(_mon.Handle, _mon.Bounds, _mon.Device, _displayChanges));

    void MoveLiquid((LiquidFrame Frame, LiquidDisplay Display) to)
    {
        if (_liquid!.Move(to.Frame, to.Display)) LiquidReported(false, null); // on another display now
    }

    /// <summary>The glass for what this window shows now, layout and render transforms included.</summary>
    internal LiquidFrame LiquidNow(LiquidLook look, double scale, int left, int top, int width, int height)
    {
        Rect Box(FrameworkElement e) => e.TransformToAncestor(Root).TransformBounds(new Rect(e.RenderSize));
        var surface = LiquidOptics.Shape(Box(Surface), Surface.CornerRadius.BottomLeft, open: true, scale, look);
        LiquidShape? glance = Glance.Visibility == Visibility.Visible && Glance.ActualWidth > 0 && _tuck < 0.5
            ? LiquidOptics.Shape(Box(Glance), Glance.CornerRadius.BottomLeft, open: false, scale, look) : null;
        // Where the surface will rest, so opening asks about the whole panel at once; a tucked pill still counts as a pill.
        var rest = SettledFrame(_to > 0);
        rest.Height = Math.Max(rest.Height, PillH);
        rest.Scale(scale, scale);
        return new LiquidFrame(left, top, width, height, scale, surface, glance) { Judged = rest };
    }
}
