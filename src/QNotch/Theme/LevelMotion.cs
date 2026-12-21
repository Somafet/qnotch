namespace QNotch.Theme;

/// <summary>One local surface. Time is in seconds. No timer or access to a module here.</summary>
internal sealed class LevelMotion(double fraction)
{
    const double FillTime = .6, Period = 5.6, Release = .06, Impulse = .08;
    /// <summary>The travelling wave's amplitude on the collapsed pill and in the open panel.</summary>
    internal const double Rest = 1.2, Open = 3.5;
    /// <summary>Frames a second on the undisturbed collapsed pill, and otherwise.</summary>
    internal const double PillRate = 12, Rate = 30;
    double _start = fraction, _target = fraction, _changed;
    double _tilt, _velocity, _speed, _moved;
    double _splash = double.NegativeInfinity;

    public double Fraction(double now)
    {
        var t = Math.Clamp((now - _changed) / FillTime, 0, 1);
        return t >= 1 ? _target : _start + (_target - _start) * t * t * (3 - 2 * t);
    }

    public void Aim(double now, double target)
    {
        if (target == _target) return; // a change in the secondary reading must not restart the rise
        _start = Fraction(now);
        _target = target;
        _changed = now;
    }

    // The first standing mode of the liquid after a sideways impulse. Integrate analytically so
    // coalesced window messages and different display refresh rates give the same settling time.
    static (double Height, double Speed) Advance(double tilt, double velocity, double t)
    {
        const double drag = 3.4, frequency = 9;
        var (s, c) = Math.SinCos(frequency * t);
        var a = (velocity + drag * tilt) / frequency;
        var decay = Math.Exp(-drag * t);
        var height = decay * (tilt * c + a * s);
        return (height, frequency * decay * (a * c - tilt * s) - drag * height);
    }

    (double Height, double Speed) Oscillation(double now)
    {
        var t = now - _moved;
        if (t >= 1.7 || _speed == 0) return default;
        if (t <= Release) return Advance(_tilt, _velocity, t);
        // A drag has no final zero-delta message. Account for the stop at its actual
        // deadline, even when the next frame arrives late.
        var (height, velocity) = Advance(_tilt, _velocity, Release);
        return Advance(height, velocity - Impulse * _speed, t - Release);
    }

    public void Push(double now, double dx)
    {
        var (height, velocity) = Oscillation(now);
        var dt = now - _moved;
        var previous = dt <= Release ? _speed : 0;
        _speed = Math.Clamp(dx / (dt > Release ? 1.0 / 60 : Math.Max(dt, 1.0 / 120)), -1600, 1600);
        _tilt = height;
        _velocity = Math.Clamp(velocity + (_speed - previous) * Impulse, -125, 125);
        _moved = now;
    }

    public void Splash(double now) => _splash = now;

    public SurfaceWave Wave(double now, double open)
    {
        var t = Math.Clamp((now - _changed) / FillTime, 0, 1);
        var ripple = Math.Min(2, 20 * Math.Abs(_target - _start)) * Math.Sin(Math.PI * t);
        var age = now - _splash;
        if (age < 1.7) ripple += 6 * Math.Exp(-2.8 * age) * Math.Abs(Math.Sin(8 * age));
        // The water always moves a little, and more in the open panel.
        return new((now % (2 * Period)) * Math.Tau / Period, Rest + (Open - Rest) * open + ripple, Oscillation(now).Height);
    }

    bool Disturbed(double now) => now - _splash < 1.7 || (_speed != 0 && now - _moved < 1.7);

    bool Filling(double now) => _start != _target && now - _changed < FillTime;

    // The collapsed pill drifts slowly; a drag, a splash or a new reading there is drawn at the full rate until it settles.
    public TimeSpan Interval(double now, double open) => TimeSpan.FromSeconds(
        1 / (open == 0 && !Disturbed(now) && !Filling(now) ? PillRate : Rate));

    /// <summary>There is water, or it is draining away: the surface and the bubbles keep moving while the caller lets them.</summary>
    public bool Moving(double now, double open) => Filling(now) || _target > 0;
}
