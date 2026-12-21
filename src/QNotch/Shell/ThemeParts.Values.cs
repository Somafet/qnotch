using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using QNotch.Core;
using QNotch.Modules;

namespace QNotch.Shell;

/// <summary>Local hours and playback. One deadline per value, shared by every display. Neither timer reads a provider.</summary>
internal sealed partial class ThemeParts
{
    int _hour, _visibleLayers;
    DispatcherTimer? _hourChange, _progress;
    IDisposable? _playbackWatch;
    PillPlayback _playback;
    PillState? _ended;
    MediaDrawing?[]? _media;

    internal Func<DateTime> LocalTime { get; set; } = () => DateTime.Now;
    internal bool WaitingForHour => _hourChange is { IsEnabled: true };
    internal bool WaitingForProgress => _progress is { IsEnabled: true };

    void FollowValues()
    {
        if (Parts.Any(p => p.Hours is not null))
        {
            _hourChange = new DispatcherTimer(DispatcherPriority.Background);
            _hourChange.Tick += (_, _) => RefreshHour();
            _hour = -1;
            RefreshHour();
        }
        if (!Parts.Any(p => p.Media is not null)) return;
        _media = new MediaDrawing?[Parts.Count];
        for (var i = 0; i < Parts.Count; i++)
            if (Parts[i].Media is { } m) _media[i] = new(Parts[i], m, BasePicture(i, true)!, Theme!.Pictures[m.Arm].Image);
        Motion.Changed += MotionChanged;
        if (_visibleLayers > 0) _playbackWatch = _states.Watch<PillPlayback>("playing", SetPlayback);
    }

    void StopValues()
    {
        _hourChange?.Stop();
        _hourChange = null;
        Motion.Changed -= MotionChanged;
        StopPlayback();
        _media = null;
    }

    void MotionChanged()
    {
        if (!Motion.Enabled && _media is not null)
            foreach (var drawing in _media) drawing?.Settle();
    }

    void StopPlayback()
    {
        _playbackWatch?.Dispose();
        _playbackWatch = null;
        _progress?.Stop();
        _progress = null;
        if (_ended is not null) _ended.Changed -= RefreshProgress;
        _ended = null;
        _playback.Show?.Invoke(null);
        _playback = default;
        if (_media is not null)
            foreach (var drawing in _media)
                if (drawing is not null)
                {
                    drawing.Settle();
                    drawing.Cover.ImageSource = null;
                }
    }

    /// <summary>A hidden, parked or fully tucked surface doesn't need deadlines. Other displays may still be showing the part.</summary>
    internal void LayerVisibilityChanged(bool visible)
    {
        _visibleLayers += visible ? 1 : -1;
        if (_visibleLayers == 0)
        {
            _hourChange?.Stop();
            StopPlayback();
        }
        else if (_visibleLayers == 1 && visible)
        {
            RefreshHour();
            if (_media is not null) _playbackWatch = _states.Watch<PillPlayback>("playing", SetPlayback);
        }
    }

    /// <summary>Recheck local time after sleep and clock changes as well as on the hour.</summary>
    internal void RefreshHour()
    {
        if (_hourChange is null) return;
        var now = LocalTime();
        var old = _hour;
        _hour = now.Hour;
        _hourChange.Stop();
        _hourChange.Interval = now.Date.AddHours(_hour + 1) - now + TimeSpan.FromMilliseconds(10);
        if (_visibleLayers > 0) _hourChange.Start();
        if (old < 0 || old == _hour) return;
        for (var i = 0; i < Parts.Count; i++)
            if (Parts[i].Hours is { } hours && hours[old] != hours[_hour] && _moves[i] is null &&
                (_states.State == PillStates.Rest || !Parts[i].Pictures.ContainsKey(_states.State))) Repaint(i, true);
    }

    void SetPlayback(PillPlayback playback)
    {
        // A higher-priority state may be in the line while the timer ends.
        var ended = _states.VisibleState("timer-ended");
        if (_ended != ended)
        {
            if (_ended is not null) _ended.Changed -= RefreshProgress;
            _ended = ended;
            if (_ended is not null) _ended.Changed += RefreshProgress;
        }
        var old = _playback.Show;
        _playback = playback;
        // A newly visible or hidden session starts at its actual position.
        RefreshProgress(old is not null && playback.Show is not null);
        if (old == playback.Show) return;
        old?.Invoke(null);
        playback.Show?.Invoke(_media!.First(m => m is not null)!.Image);
    }

    /// <summary>In between timeline events, schedule the next degree or the end of the track, at most once a second.</summary>
    internal void RefreshProgress() => RefreshProgress(true);

    void RefreshProgress(bool animate)
    {
        _progress?.Stop();
        if (_media is null) return;
        var playing = _playback.Playing && _ended is not { On: true };
        var speed = _playback.PerSecond;
        var through = Math.Clamp(_playback.Fraction + Math.Max(0, Now() - _playback.At) * speed / 1000, 0, 1);
        var sweep = 0;
        foreach (var drawing in _media)
        {
            if (drawing is null) continue;
            var m = drawing.Plan;
            drawing.Cover.ImageSource = _playback.Cover;
            drawing.MoveTo(playing ? m.Start + through * (m.End - m.Start) : m.Parked, animate);
            sweep = Math.Max(sweep, Math.Abs(m.End - m.Start));
        }
        if (!playing || speed <= 0 || through >= 1 || sweep == 0) return;
        if (_progress is null)
        {
            _progress = new DispatcherTimer(DispatcherPriority.Background);
            _progress.Tick += (_, _) => RefreshProgress();
        }
        var seconds = Math.Min(1.0 / sweep, 1 - through) / speed;
        _progress.Interval = TimeSpan.FromSeconds(Math.Clamp(seconds, 1, 86400));
        _progress.Start();
    }

    /// <summary>One retained drawing for pill, satellites, card and tab. A seek changes only the transform.</summary>
    sealed class MediaDrawing
    {
        public PartMedia Plan { get; }
        public ImageDrawing Base { get; }
        public ImageBrush Cover { get; } = new() { Stretch = Stretch.UniformToFill };
        readonly RotateTransform _turn;
        double _target;
        int _move;
        public DrawingImage Image { get; }

        public MediaDrawing(ThemePart part, PartMedia plan, ImageSource picture, ImageSource arm)
        {
            Plan = plan;
            var bounds = new Rect(0, 0, part.Width, part.Height);
            Base = new(picture, bounds);
            _turn = new(plan.Parked, plan.PivotX, plan.PivotY);
            _target = plan.Parked;
            var circle = new EllipseGeometry(new Point(plan.CenterX, plan.CenterY), plan.Radius, plan.Radius);
            var drawing = new DrawingGroup { ClipGeometry = new RectangleGeometry(bounds) };
            drawing.Children.Add(Base);
            drawing.Children.Add(new GeometryDrawing(Cover, null, circle));
            drawing.Children.Add(new DrawingGroup { Transform = _turn, Children = { new ImageDrawing(arm, bounds) } });
            Image = new DrawingImage(drawing);
        }

        public void Settle()
        {
            _turn.Angle = _target;
            if (!_turn.HasAnimatedProperties) return;
            _move++;
            _turn.BeginAnimation(RotateTransform.AngleProperty, null);
        }

        public void MoveTo(double angle, bool animate)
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
}
