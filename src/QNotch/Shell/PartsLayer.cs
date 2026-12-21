using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using QNotch.Core;

namespace QNotch.Shell;

/// <summary>
/// Where a part stands in the open panel in place of its own place: on a slider it follows, or on a card it rides in edit mode
/// (spec/picture-themes.md, Following). <see cref="At"/> and <see cref="Pivot"/> count as a part's place in the panel does: x from the side
/// it counts from, y from the panel's top.
/// </summary>
/// <param name="Card">The card's transform about <see cref="Pivot"/>: the part is moved, lifted and tilted with it.</param>
/// <param name="Hidden">Its card's top edge is not in view.</param>
internal readonly record struct Stand(Point At, Transform? Card = null, Point Pivot = default, bool Hidden = false);

/// <summary>
/// Draws a picture theme's parts over one pill (spec/picture-themes.md, Parts). Each is drawn once per picture; after that only its place and opacity change.
/// What hangs out of a resting pill takes the pointer like the pill. In the open panel of the window that has one, a part with a use for the pointer
/// takes it on its visible pixels; all the rest lets it through to what is under it.
/// </summary>
internal sealed class PartsLayer : FrameworkElement
{
    readonly ThemeParts _parts;
    readonly VisualCollection _visuals;
    readonly Action _place, _replace;
    readonly bool _panel;
    Rect _surface;
    double _open;
    bool _takes, _tracking;
    bool _shown, _visible, _parked;
    Stand?[] _stands = [];
    (Point From, int Ms)?[] _glides = [];
    bool[] _inPanel = [];
    int _over = -1, _pressed = -1;
    Point? _pointer;

    /// <param name="place">Calls <see cref="Place"/> with the pill's shape now, after looking again where the parts can stand.</param>
    /// <param name="replace">Calls <see cref="Place"/> with what is known. Default: <paramref name="place"/>.</param>
    /// <param name="panel">This window has the panel: the pointer's pictures, the pointer's events and following are here.</param>
    public PartsLayer(ThemeParts parts, Action place, Action? replace = null, bool panel = false)
    {
        (_parts, _place, _replace, _panel, _visuals) = (parts, place, replace ?? place, panel, new(this));
        parts.Changed += Rebuild;
        parts.Repainted += Repaint;
        IsVisibleChanged += VisibilityChanged;
        Rebuild();
    }

    /// <summary>The window is gone: the parts are the app's and stay.</summary>
    public void Detach()
    {
        _parts.Changed -= Rebuild;
        _parts.Repainted -= Repaint;
        IsVisibleChanged -= VisibilityChanged;
        SetParked(true);
        _visuals.Clear();
    }

    internal void SetParked(bool parked)
    {
        _parked = parked;
        SyncVisibility();
    }

    void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) => SyncVisibility();

    void SyncVisibility()
    {
        var visible = _shown && !_parked && IsVisible;
        if (_visible == visible) return;
        _visible = visible;
        _parts.LayerVisibilityChanged(visible);
    }

    public int Count => _visuals.Count;
    /// <summary>The panel is open or opening: a hover on a part is not a hover on the pill.</summary>
    public bool Opened => _open > 0;
    protected override int VisualChildrenCount => _visuals.Count;
    protected override Visual GetVisualChild(int index) => _visuals[index];
    protected override AutomationPeer? OnCreateAutomationPeer() => null; // decoration

    void Rebuild()
    {
        _visuals.Clear();
        var n = _parts.Parts.Count;
        (_stands, _glides, _inPanel, _over, _pressed, _tracking) = (new Stand?[n], new (Point, int)?[n], new bool[n], -1, -1, false);
        for (var i = 0; i < n; i++)
        {
            _visuals.Add(new Picture(this, i));
            Draw(i);
        }
        _place();
    }

    void Repaint(int part, bool settled) => Draw(part);

    void Draw(int part)
    {
        using var dc = ((Picture)_visuals[part]).RenderOpen();
        if (_parts.Picture(part, _panel) is { } picture) dc.DrawImage(picture, new Rect(0, 0, _parts.Parts[part].Width, _parts.Parts[part].Height));
    }

    /// <summary>Puts the parts where they belong.</summary>
    /// <param name="surface">The pill or the panel, or what is between them, in this element.</param>
    /// <param name="open">0 = the pill, 1 = the panel.</param>
    /// <param name="shown">How much of the pill's content shows: 1, or 0 for the thin line.</param>
    /// <param name="spots">Each part's place in the panel, from the side and the top; null where it has none.</param>
    public void Place(Rect surface, double open, double shown, IReadOnlyList<Point?> spots)
    {
        _shown = shown > 0 || open > 0;
        SyncVisibility();
        (_surface, _open, _takes) = (surface, open, open == 0 && shown > 0);
        if (open == 0)
        {
            Array.Clear(_stands);
            Array.Clear(_glides);
        }
        var dpi = VisualTreeHelper.GetDpi(this);
        for (var i = 0; i < _visuals.Count; i++)
        {
            var (part, visual, stand) = (_parts.Parts[i], (Picture)_visuals[i], _stands[i]);
            var side = part.FromEnd ? surface.Right : surface.Left;
            var at = new Point(side + part.X, surface.Top + part.Y);
            var opacity = part.OnPill ? shown : 0;
            var spot = stand?.At ?? (i < spots.Count ? spots[i] : null);
            if (open > 0)
            {
                if (!part.OnPill)
                {
                    // Only in the panel: at its place there, coming in over the last 30% of the opening.
                    if (spot is { } s) (at, opacity) = (new(side + s.X, surface.Top + s.Y), Math.Clamp((open - 0.7) / 0.3, 0, 1));
                }
                else if (spot is { } s) at = new(side + part.X + (s.X - part.X) * open, surface.Top + part.Y + (s.Y - part.Y) * open);
                else opacity *= 1 - Math.Min(1, open / 0.3); // with the pill's content
                if (stand is { Hidden: true }) opacity = 0;
            }
            // At rest on whole pixels, so the picture stays sharp.
            if (open is 0 or 1) at = new(Math.Round(at.X * dpi.DpiScaleX) / dpi.DpiScaleX, Math.Round(at.Y * dpi.DpiScaleY) / dpi.DpiScaleY);
            if (open == 1 && stand is { Card: { } card } ride) visual.Put(at, card, new Point(side + ride.Pivot.X, surface.Top + ride.Pivot.Y));
            else visual.Put(at, null, default);
            if (visual.Opacity != opacity) visual.Opacity = opacity;
            _inPanel[i] = open == 1 && spot is not null && opacity > 0;
            if (_glides[i] is { } glide && _inPanel[i])
            {
                _glides[i] = null;
                visual.GlideFrom(glide.From, glide.Ms);
            }
        }
        if (_tracking && open != 1) Track(null);
    }

    /// <summary>The part stands there in the open panel in place of its own place, or at its place again (null). With <paramref name="glideMs"/>,
    /// it goes there from where it is drawn now.</summary>
    internal void StandAt(int part, Stand? stand, int glideMs)
    {
        if (part >= _stands.Length || _stands[part] == stand) return;
        _glides[part] = glideMs > 0 && Motion.Enabled ? (((Picture)_visuals[part]).Now, glideMs) : null;
        _stands[part] = stand;
        _replace();
        if (_tracking) Track(_pointer);
    }

    /// <summary>The part stands in the open panel now (for checks).</summary>
    internal bool InPanel(int part) => part < _inPanel.Length && _inPanel[part];

    /// <summary>Where a part is drawn now, and how opaque (for checks).</summary>
    internal (Rect Place, double Opacity) At(int part)
    {
        var v = (Picture)_visuals[part];
        return (new(v.Now, new Size(_parts.Parts[part].Width, _parts.Parts[part].Height)), v.Opacity);
    }

    // ---------- the pointer in the open panel ----------

    /// <summary>Follows the pointer over the window with the panel, from the window's own pointer messages.</summary>
    internal void WatchPointer(UIElement window)
    {
        window.PreviewMouseMove += (_, e) =>
        {
            if (_open != 1 || !_parts.WatchesPointer) return;
            if (_pressed >= 0 && e.LeftButton != MouseButtonState.Pressed) _pressed = -1; // let go somewhere else
            Track(e.GetPosition(this));
        };
        window.MouseLeave += (_, _) => { if (_tracking) Track(null); };
    }

    /// <summary>The pointer is at <paramref name="p"/>, or off the panel: its events on the part under it, and the pictures for where it is.</summary>
    internal void Track(Point? p)
    {
        (_pointer, _tracking) = (p, p is not null);
        var under = p is { } at ? Under(at) : -1;
        if (under != _over)
        {
            var was = _over;
            _over = under;
            if (was >= 0) _parts.Play(was, "pointer-out");
            if (under >= 0) _parts.Play(under, "pointer-in");
        }
        else if (under >= 0) _parts.Play(under, "pointer-move");
        for (var i = 0; i < _visuals.Count; i++)
        {
            string? key = null;
            if (p is { } pt && _inPanel[i] && _stands[i] is null)
            {
                var pointer = _parts.Parts[i].Pointer;
                if (i == _over) key = i == _pressed && pointer.ContainsKey("pressed") ? "pressed" : pointer.ContainsKey("over") ? "over" : null;
                else
                {
                    var (place, _) = At(i);
                    key = ThemeParts.Direction(pointer, pt - new Point(place.X + place.Width / 2, place.Y + place.Height / 2));
                }
            }
            _parts.SetPointer(i, key);
        }
    }

    /// <summary>The topmost part that takes the pointer at <paramref name="p"/>, or -1.</summary>
    int Under(Point p)
    {
        for (var i = _visuals.Count - 1; i >= 0; i--)
            if (Takes(i) && OnShape(i, p - (Vector)((Picture)_visuals[i]).Now)) return i;
        return -1;
    }

    bool Takes(int part) => _panel && _open == 1 && _inPanel[part] && _stands[part] is null && _parts.Parts[part].TakesPointer;

    bool OnShape(int part, Point local)
    {
        var shape = _parts.Shape(part);
        return local.X >= 0 && local.Y >= 0 && local.X < shape.GetLength(0) && local.Y < shape.GetLength(1) && shape[(int)local.X, (int)local.Y];
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) => e.Handled |= Press(e.GetPosition(this));
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => e.Handled |= Release(e.GetPosition(this));

    /// <summary>The left button goes down at <paramref name="p"/>. True when a part in the panel takes it; on the pill it does what the pill does.</summary>
    internal bool Press(Point p)
    {
        if (!_panel || _open != 1 || Under(p) is not (>= 0 and var i)) return false;
        _pressed = i;
        Track(p);
        return true;
    }

    /// <summary>The left button comes up at <paramref name="p"/>: on the part it went down on, that is a click.</summary>
    internal bool Release(Point p)
    {
        if (!_panel || _open != 1 || _pressed < 0) return false;
        var (was, now) = (_pressed, Under(p));
        _pressed = -1;
        if (now == was) _parts.Click(now);
        Track(p);
        return true;
    }

    /// <summary>A part is on its way somewhere (for checks).</summary>
    internal bool Gliding => _visuals.Cast<Picture>().Any(v => v.Gliding);

    sealed class Picture : DrawingVisual
    {
        readonly PartsLayer _owner;
        readonly int _index;
        readonly TranslateTransform _glide = new();
        int _glides;
        Transform? _card;
        Point _at, _pivot;

        public Picture(PartsLayer owner, int index)
        {
            (_owner, _index) = (owner, index);
            // DrawingVisual does not apply the attached RenderOptions setting as a UIElement would.
            VisualBitmapScalingMode = BitmapScalingMode.HighQuality;
            Transform = _glide;
        }

        public bool Gliding => _glide.HasAnimatedProperties;

        /// <summary>Where its top left is drawn now, with whatever moves it.</summary>
        public Point Now => Transform.Value.Transform(new Point()) + Offset;

        /// <summary>Its top left at <paramref name="at"/>, or on a card whose transform turns about <paramref name="pivot"/>.</summary>
        public void Put(Point at, Transform? card, Point pivot)
        {
            if (card is null)
            {
                if (_card is not null) (_card, Transform) = (null, _glide);
                if (Offset != (Vector)at) Offset = (Vector)at;
                return;
            }
            if (ReferenceEquals(card, _card) && at == _at && pivot == _pivot) return;
            (_card, _at, _pivot) = (card, at, pivot);
            Offset = default;
            var group = new TransformGroup();
            group.Children.Add(new TranslateTransform(at.X - pivot.X, at.Y - pivot.Y));
            group.Children.Add(card);
            group.Children.Add(new TranslateTransform(pivot.X, pivot.Y));
            group.Children.Add(_glide);
            Transform = group;
        }

        /// <summary>Moves from <paramref name="from"/> to where it is put now in <paramref name="ms"/>. The movement ends with it.</summary>
        public void GlideFrom(Point from, int ms)
        {
            var d = from - (Now - new Vector(_glide.X, _glide.Y));
            var gen = ++_glides;
            Go(TranslateTransform.XProperty, d.X);
            Go(TranslateTransform.YProperty, d.Y);

            void Go(DependencyProperty axis, double start)
            {
                var a = new DoubleAnimation(start, 0, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
                a.Completed += (_, _) => { if (gen == _glides) _glide.BeginAnimation(axis, null); };
                _glide.BeginAnimation(axis, a);
            }
        }

        protected override HitTestResult? HitTestCore(PointHitTestParameters p)
        {
            if (_owner._takes)
                return _owner._parts.Parts[_index].OnPill && !_owner._surface.Contains(p.HitPoint + Offset) ? base.HitTestCore(p) : null;
            return _owner.Takes(_index) && _owner.OnShape(_index, p.HitPoint) ? new PointHitTestResult(this, p.HitPoint) : null;
        }
    }
}
