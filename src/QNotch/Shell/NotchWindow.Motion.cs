using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace QNotch.Shell;

/// <summary>
/// How far an animation is, by WPF's frames. It goes by when a frame is to be shown, not by when its code happens to run, so a late callback does not make the
/// movement uneven, and begins one refresh in. The first layout of what arrives can take several refreshes, which the movement would jump over: the second frame
/// goes on from the first.
/// </summary>
internal struct FrameClock
{
    TimeSpan _refresh, _start;
    int _frames;

    /// <summary>The next frame is the first one. Also for turning around midway.</summary>
    /// <param name="refresh">Time between two refreshes of the display.</param>
    public void Restart(TimeSpan refresh) => (_refresh, _frames) = (refresh, 0);

    /// <summary>Milliseconds into the animation at the frame WPF shows at <paramref name="frame"/> (<see cref="RenderingEventArgs.RenderingTime"/>). Once per frame.</summary>
    public double At(TimeSpan frame)
    {
        if (_frames < 2)
        {
            var started = frame - ++_frames * _refresh;
            if (_frames == 1 || started > _start) _start = started;
        }
        return (frame - _start).TotalMilliseconds;
    }
}

/// <summary>
/// The one way the notch moves, whatever style it wears: opening, closing, turning around and tucking take their time from a <see cref="FrameClock"/>, and WPF draws
/// them with the graphics card where there is one. No style, theme or capture changes any of it. Nothing here runs between two animations.
/// </summary>
public partial class NotchWindow
{
    FrameClock _clock, _tuckClock;
    TimeSpan _refresh;
    SolidColorBrush? _beat;
    Border? _beatDot;

    /// <summary>Time between two refreshes of the display the window is on. Read when an animation first needs it, and again after the window or Windows changed displays.</summary>
    TimeSpan Refresh => _refresh > TimeSpan.Zero ? _refresh : _refresh = Monitors.RefreshOf(_hwnd);

    /// <summary>One pixel under the bezel changes with every frame of an opening or closing, by an alpha of 1 in 255. A frame of WPF's without any visible change
    /// (a card that updates while the panel is still clear) is not shown, and WPF then waits for a timer of its own instead of the display: a stop of two or
    /// three refreshes right at the start.</summary>
    void Beat()
    {
        if (_beat is null)
        {
            _beat = new SolidColorBrush();
            Root.Children.Add(_beatDot = new Border { Width = 1, Height = 1, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, Background = _beat });
        }
        _beat.Color = Color.FromArgb((byte)(_beat.Color.A == 1 ? 2 : 1), 0, 0, 0);
    }

    void StopBeat()
    {
        if (_beat is null) return;
        Root.Children.Remove(_beatDot);
        (_beat, _beatDot) = (null, null);
    }
}
