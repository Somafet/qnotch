using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using QNotch.Core;
using QNotch.Modules;

namespace QNotch.Shell;

/// <summary>
/// Something that plays the song: a picture, the song's cover in a circle and an arm that turns with the song (spec/pets.md, Media). One retained
/// drawing for every place that shows it; a seek changes only the transform. It listens only while it runs, with one timer for the arm's next degree.
/// </summary>
internal sealed class RecordPlayer : IDisposable
{
    readonly PillStates _states;
    readonly RecordPlan _plan;
    readonly Func<long> _now;
    readonly bool _inNowPlaying;
    readonly ImageDrawing _base;
    readonly ImageBrush _cover = new() { Stretch = Stretch.UniformToFill };
    readonly RotateTransform _turn;
    IDisposable? _watch;
    DispatcherTimer? _progress;
    PillPlayback _playback;
    PillState? _ended;
    bool _running, _fresh;
    double _target;
    int _move;

    /// <param name="inNowPlaying">It stands in place of the cover in Now playing (spec/picture-themes.md, Record).</param>
    public RecordPlayer(PillStates states, RecordPlan plan, int width, int height, ImageSource picture, ImageSource arm, Func<long> now, bool inNowPlaying = false)
    {
        (_states, _plan, _now, _inNowPlaying) = (states, plan, now, inNowPlaying);
        var bounds = new Rect(0, 0, width, height);
        _base = new(picture, bounds);
        _turn = new(plan.Parked, plan.PivotX, plan.PivotY);
        _target = plan.Parked;
        var circle = new EllipseGeometry(new Point(plan.CenterX, plan.CenterY), plan.Radius, plan.Radius);
        var drawing = new DrawingGroup { ClipGeometry = new RectangleGeometry(bounds) };
        drawing.Children.Add(_base);
        drawing.Children.Add(new GeometryDrawing(_cover, null, circle));
        drawing.Children.Add(new DrawingGroup { Transform = _turn, Children = { new ImageDrawing(arm, bounds) } });
        Image = new DrawingImage(drawing);
        Motion.Changed += MotionChanged;
    }

    public DrawingImage Image { get; }

    /// <summary>The picture under the cover and the arm.</summary>
    public ImageSource Picture { set => _base.ImageSource = value; }

    /// <summary>It shows somewhere. Otherwise it keeps its last look, without listening or a timer.</summary>
    public bool Running
    {
        get => _running;
        set
        {
            if (_running == value) return;
            _running = value;
            if (value)
            {
                _fresh = true; // it begins at the song's position now, without turning there
                _watch = _states.Watch<PillPlayback>("playing", SetPlayback);
            }
            else Pause();
        }
    }

    /// <summary>The timer for the next degree runs (for checks).</summary>
    internal bool Waiting => _progress is { IsEnabled: true };

    void Pause()
    {
        _watch?.Dispose();
        _watch = null;
        _progress?.Stop();
        if (_ended is not null) _ended.Changed -= Refresh;
        _ended = null;
        Settle();
    }

    public void Dispose()
    {
        _running = false;
        Pause();
        Motion.Changed -= MotionChanged;
        if (_inNowPlaying) _playback.Show?.Invoke(null);
        _playback = default;
        _cover.ImageSource = null;
    }

    void MotionChanged()
    {
        if (!Motion.Enabled) Settle();
    }

    void SetPlayback(PillPlayback playback)
    {
        // A higher-priority state may be in the line while the timer ends.
        var ended = _states.VisibleState("timer-ended");
        if (_ended != ended)
        {
            if (_ended is not null) _ended.Changed -= Refresh;
            _ended = ended;
            if (_ended is not null) _ended.Changed += Refresh;
        }
        var old = _playback.Show;
        _playback = playback;
        // A session that just came begins at its actual position.
        Refresh(!_fresh && old is not null && playback.Show is not null);
        _fresh = false;
        if (!_inNowPlaying || old == playback.Show) return;
        old?.Invoke(null);
        playback.Show?.Invoke(Image);
    }

    /// <summary>In between timeline events, schedule the next degree or the end of the track, at most once a second.</summary>
    internal void Refresh() => Refresh(true);

    void Refresh(bool animate)
    {
        _progress?.Stop();
        if (!_running) return;
        var playing = _playback.Playing && _ended is not { On: true };
        var speed = _playback.PerSecond;
        var through = Math.Clamp(_playback.Fraction + Math.Max(0, _now() - _playback.At) * speed / 1000, 0, 1);
        _cover.ImageSource = _playback.Cover;
        MoveTo(playing ? _plan.Start + through * (_plan.End - _plan.Start) : _plan.Parked, animate);
        var sweep = Math.Abs(_plan.End - _plan.Start);
        if (!playing || speed <= 0 || through >= 1 || sweep == 0) return;
        if (_progress is null)
        {
            _progress = new DispatcherTimer(DispatcherPriority.Background);
            _progress.Tick += (_, _) => Refresh();
        }
        _progress.Interval = TimeSpan.FromSeconds(Math.Clamp(Math.Min(1.0 / sweep, 1 - through) / speed, 1, 86400));
        _progress.Start();
    }

    void Settle()
    {
        _turn.Angle = _target;
        if (!_turn.HasAnimatedProperties) return;
        _move++;
        _turn.BeginAnimation(RotateTransform.AngleProperty, null);
    }

    void MoveTo(double angle, bool animate)
    {
        if (!animate || !Motion.Enabled || Motion.Instant)
        {
            _target = angle;
            Settle();
            return;
        }
        if (_target == angle) return;
        _target = angle;
        // WPF shows the base angle until the first tick. Commit the destination only on completion.
        var from = _turn.Angle;
        var move = ++_move;
        var animation = new DoubleAnimation(from, angle, TimeSpan.FromMilliseconds(240))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
            FillBehavior = FillBehavior.Stop,
        };
        animation.Completed += (_, _) => { if (move == _move) Settle(); };
        _turn.BeginAnimation(RotateTransform.AngleProperty, animation);
    }
}
