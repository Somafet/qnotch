using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using QNotch.Core;

namespace QNotch.Shell;

/// <summary>Where the pet stands in the open panel in place of its own place: on a slider it follows, or on a card it rides in edit mode
/// (spec/pets.md, Following). Points count from the panel's left and top; <paramref name="At"/> is the top left of its box.</summary>
/// <param name="Card">The card's transform about <paramref name="Pivot"/>: the pet is moved, lifted and tilted with it.</param>
/// <param name="Hidden">Its card's top edge is not in view.</param>
internal readonly record struct Stand(Point At, Transform? Card = null, Point Pivot = default, bool Hidden = false);

/// <summary>
/// Draws the pet over one pill (spec/pets.md, Where it sits). It is drawn once per picture; after that only its place, size and opacity change.
/// What hangs out of a resting pill takes the pointer like the pill. In the open panel of the window that has one, a pet with a use for the pointer
/// takes it on its visible pixels; otherwise it lets it through to what is under it.
/// </summary>
internal sealed class PetLayer : FrameworkElement
{
    /// <summary>The left side of its box: from the pill's left end, and from the panel's (where the profile picture's is, NotchWindow.xaml).</summary>
    internal const int PillLeft = 8, PanelLeft = 23;
    /// <summary>What it stands on in the panel: the top edge of Home's first row, from the panel's top.</summary>
    internal const int FeetLine = 58;
    /// <summary>How much lower a tab begins whose text would be under what hangs below the feet.</summary>
    internal const int TextRoom = 10;
    /// <summary>The ledge reaches this far past the box on both sides, and fades over this much at both ends.</summary>
    const int LedgeOver = 6, LedgeFade = 12;

    /// <summary>The style's primary text color, for the outline, and its card border, for the ledge.</summary>
    static readonly DependencyProperty InkProperty = DependencyProperty.Register("Ink", typeof(Brush), typeof(PetLayer), new(null, (d, _) => ((PetLayer)d).Draw()));
    static readonly DependencyProperty EdgeProperty = DependencyProperty.Register("Edge", typeof(Brush), typeof(PetLayer), new(null, (d, _) => ((PetLayer)d).DrawLedge()));

    readonly PetState _state;
    readonly VisualCollection _visuals;
    readonly Picture _pet;
    readonly DrawingVisual _ledge = new();
    readonly Action _place;
    readonly bool _panel;
    Rect _surface;
    double _open;
    bool _takes, _tracking, _pressed, _over, _inPanel, _shown, _visible, _parked, _editing;
    Stand? _stand;
    (Point From, int Ms)? _glide;
    Point? _pointer;

    /// <param name="place">Calls <see cref="Place"/> with the pill's shape now.</param>
    /// <param name="panel">This window has the panel: the pointer's pictures, the pointer's events and following are here.</param>
    public PetLayer(PetState state, Action place, bool panel = false)
    {
        (_state, _place, _panel, _visuals) = (state, place, panel, new(this));
        _pet = new(this);
        _visuals.Add(_ledge);
        _visuals.Add(_pet);
        state.Changed += Rebuild;
        state.Repainted += Repaint;
        IsVisibleChanged += VisibilityChanged;
        SetResourceReference(InkProperty, "TextPrimaryBrush");
        if (panel) SetResourceReference(EdgeProperty, "StrokeBrush");
        Rebuild();
    }

    /// <summary>The window is gone: the pet is the app's and stays.</summary>
    public void Detach()
    {
        _state.Changed -= Rebuild;
        _state.Repainted -= Repaint;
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
        _state.LayerVisibilityChanged(visible);
    }

    /// <summary>The panel is open or opening: a hover on the pet is not a hover on the pill.</summary>
    public bool Opened => _open > 0;
    /// <summary>Edit mode is on: the cards take the pointer, the pet does not.</summary>
    internal bool Editing { get => _editing; set { _editing = value; if (_tracking) Track(_pointer); } }
    protected override int VisualChildrenCount => _visuals.Count;
    protected override Visual GetVisualChild(int index) => _visuals[index];
    protected override AutomationPeer? OnCreateAutomationPeer() => null; // decoration

    // ---------- drawing ----------

    void Rebuild()
    {
        (_stand, _glide, _inPanel, _over, _pressed, _tracking) = (null, null, false, false, false, false);
        if (_state.Pet is null)
        {
            _shown = false;
            SyncVisibility();
        }
        Draw();
        DrawLedge();
        _place();
    }

    void Repaint(bool settled) => Draw();

    void Draw()
    {
        using var dc = _pet.RenderOpen();
        if (_state.Pet is not { } pet || _state.Picture(_panel) is not { } picture) return;
        if (GetValue(InkProperty) is SolidColorBrush ink && _state.Outline(ink.Color, _panel) is { } line) dc.DrawImage(line, new Rect(-1, -1, pet.Width + 2, pet.Height + 2));
        dc.DrawImage(picture, new Rect(0, 0, pet.Width, pet.Height));
    }

    void DrawLedge()
    {
        using var dc = _ledge.RenderOpen();
        if (!_panel || _state.Pet is not { } pet || GetValue(EdgeProperty) is not Brush edge) return;
        var width = pet.Width * pet.PanelScale + 2 * LedgeOver;
        var fade = LedgeFade / width;
        dc.PushOpacityMask(new LinearGradientBrush(
            [new(Colors.Transparent, 0), new(Colors.Black, fade), new(Colors.Black, 1 - fade), new(Colors.Transparent, 1)], new Point(0, 0), new Point(1, 0)));
        dc.DrawRectangle(edge, null, new Rect(0, 0, width, 1));
        dc.Pop();
    }

    /// <summary>Puts the pet where it belongs.</summary>
    /// <param name="surface">The pill or the panel, or what is between them, in this element.</param>
    /// <param name="open">0 = the pill, 1 = the panel.</param>
    /// <param name="shown">How much of the pill's content shows: 1, or 0 for the thin line.</param>
    /// <param name="onCard">A card is under it in the panel, so it needs no ledge.</param>
    public void Place(Rect surface, double open, double shown, bool onCard)
    {
        if (_state.Pet is not { } pet) return;
        _shown = shown > 0 || open > 0;
        SyncVisibility();
        (_surface, _open, _takes) = (surface, open, open == 0 && shown > 0);
        if (open == 0) (_stand, _glide) = (null, null);

        var dpi = VisualTreeHelper.GetDpi(this);
        Point Whole(Point p) => new(Math.Round(p.X * dpi.DpiScaleX) / dpi.DpiScaleX, Math.Round(p.Y * dpi.DpiScaleY) / dpi.DpiScaleY);
        var home = new Point(surface.Left + PanelLeft, surface.Top + FeetLine - pet.Feet * pet.PanelScale);
        var pill = new Point(surface.Left + PillLeft, surface.Top);
        var at = open < 1 ? pill + (home - pill) * open : _stand is { } s ? new(surface.Left + s.At.X, surface.Top + s.At.Y) : home;
        // At rest on whole pixels, so the picture stays sharp.
        if (open is 0 or 1) at = Whole(at);
        if (open == 1 && _stand is { Card: { } card } ride) _pet.Put(at, pet.PanelScale, card, new Point(surface.Left + ride.Pivot.X, surface.Top + ride.Pivot.Y));
        else _pet.Put(at, 1 + (pet.PanelScale - 1) * open, null, default);
        // The thin line has no pet; it comes in with the panel.
        var opacity = open == 1 ? _stand is { Hidden: true } ? 0 : 1 : Math.Max(shown, open);
        if (_pet.Opacity != opacity) _pet.Opacity = opacity;
        _inPanel = open == 1;
        if (_glide is { } glide && _inPanel)
        {
            _glide = null;
            _pet.GlideFrom(glide.From, glide.Ms);
        }

        var ledge = onCard ? 0 : Math.Clamp((open - 0.7) / 0.3, 0, 1); // with the panel's content
        if (_ledge.Opacity != ledge) _ledge.Opacity = ledge;
        if (ledge > 0) _ledge.Offset = (Vector)Whole(new(surface.Left + PanelLeft - LedgeOver, surface.Top + FeetLine));
        if (_tracking && open != 1) Track(null);
    }

    /// <summary>The pet stands there in the open panel, or at its place again (null). With <paramref name="glideMs"/> it goes there from where it is
    /// drawn now.</summary>
    internal void StandAt(Stand? stand, int glideMs)
    {
        if (_stand == stand) return;
        _glide = glideMs > 0 && Motion.Enabled ? (_pet.Now, glideMs) : null;
        if (glideMs == 0) _pet.StopGlide();
        _stand = stand;
        _place();
        if (_tracking) Track(_pointer);
    }

    // ---------- the pointer in the open panel ----------

    /// <summary>Follows the pointer over the window with the panel, from the window's own pointer messages.</summary>
    internal void WatchPointer(UIElement window)
    {
        window.PreviewMouseMove += (_, e) =>
        {
            if (_open != 1 || !_state.WatchesPointer) return;
            if (_pressed && e.LeftButton != MouseButtonState.Pressed) _pressed = false; // let go somewhere else
            Track(e.GetPosition(this));
        };
        window.MouseLeave += (_, _) => { if (_tracking) Track(null); };
    }

    /// <summary>The pointer is at <paramref name="p"/>, or off the panel: its events when it is on the pet, and the picture for where it is.</summary>
    internal void Track(Point? p)
    {
        (_pointer, _tracking) = (p, p is not null);
        var over = p is { } at && Under(at);
        if (over != _over)
        {
            _over = over;
            _state.Play(over ? "pointer-in" : "pointer-out");
        }
        else if (over) _state.Play("pointer-move");
        string? key = null;
        if (p is { } pt && _state.Pet is { } pet && _inPanel && _stand is null)
        {
            if (over) key = _pressed && pet.Pointer.ContainsKey("pressed") ? "pressed" : pet.Pointer.ContainsKey("over") ? "over" : null;
            else
            {
                var (place, _) = At;
                key = PetState.Direction(pet.Pointer, pt - new Point(place.X + place.Width / 2, place.Y + place.Height / 2));
            }
        }
        _state.SetPointer(key);
    }

    bool TakesInPanel => _panel && _open == 1 && _inPanel && _stand is null && !_editing && _state.Pet is { TakesPointer: true };

    /// <summary>It takes the pointer at <paramref name="p"/>.</summary>
    bool Under(Point p) => TakesInPanel && _state.Pet is { } pet && (p - _pet.Now) / pet.PanelScale is var local && OnShape(local.X, local.Y);

    bool OnShape(double x, double y)
    {
        var shape = _state.Shape();
        return x >= 0 && y >= 0 && x < shape.GetLength(0) && y < shape.GetLength(1) && shape[(int)x, (int)y];
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) => e.Handled |= Press(e.GetPosition(this));
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => e.Handled |= Release(e.GetPosition(this));

    /// <summary>The left button goes down at <paramref name="p"/>. True when the pet in the panel takes it; on the pill it does what the pill does.</summary>
    internal bool Press(Point p)
    {
        if (!Under(p)) return false;
        _pressed = true;
        Track(p);
        return true;
    }

    /// <summary>The left button comes up at <paramref name="p"/>: on the pet, when it went down there too, that is a click.</summary>
    internal bool Release(Point p)
    {
        if (!_panel || _open != 1 || !_pressed) return false;
        _pressed = false;
        if (Under(p)) _state.Click();
        Track(p);
        return true;
    }

    // ---------- for checks ----------

    /// <summary>It stands in the open panel now.</summary>
    internal bool InPanel => _inPanel;
    /// <summary>It is on its way somewhere.</summary>
    internal bool Gliding => _pet.Gliding;
    /// <summary>How much of the ledge shows, and where.</summary>
    internal (Rect Place, double Opacity) Ledge => (_state.Pet is { } pet ? new((Point)_ledge.Offset, new Size(pet.Width * pet.PanelScale + 2 * LedgeOver, 1)) : default, _ledge.Opacity);
    /// <summary>Where its box is drawn now, and how opaque.</summary>
    internal (Rect Place, double Opacity) At => _state.Pet is { } pet ? (new(_pet.Now, new Size(pet.Width * _pet.Scale, pet.Height * _pet.Scale)), _pet.Opacity) : (Rect.Empty, 0);

    sealed class Picture : DrawingVisual
    {
        readonly PetLayer _owner;
        readonly ScaleTransform _scale = new();
        readonly TranslateTransform _glide = new();
        readonly TransformGroup _own = new();
        int _glides;
        Transform? _card;
        Point _at, _pivot;

        public Picture(PetLayer owner)
        {
            _owner = owner;
            // DrawingVisual does not apply the attached RenderOptions setting as a UIElement would.
            VisualBitmapScalingMode = BitmapScalingMode.HighQuality;
            _own.Children.Add(_scale);
            _own.Children.Add(_glide);
            Transform = _own;
        }

        public bool Gliding => _glide.HasAnimatedProperties;
        public double Scale => _scale.ScaleX;

        /// <summary>Where its top left is drawn now, with whatever moves it.</summary>
        public Point Now => Transform.Value.Transform(new Point()) + Offset;

        /// <summary>Its top left at <paramref name="at"/>, or on a card whose transform turns about <paramref name="pivot"/>.</summary>
        public void Put(Point at, double scale, Transform? card, Point pivot)
        {
            if (_scale.ScaleX != scale) _scale.ScaleX = _scale.ScaleY = scale;
            if (card is null)
            {
                if (_card is not null) (_card, Transform) = (null, _own);
                if (Offset != (Vector)at) Offset = (Vector)at;
                return;
            }
            if (ReferenceEquals(card, _card) && at == _at && pivot == _pivot) return;
            (_card, _at, _pivot) = (card, at, pivot);
            Offset = default;
            var group = new TransformGroup();
            group.Children.Add(_scale);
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

        public void StopGlide()
        {
            if (!Gliding) return;
            _glides++;
            _glide.BeginAnimation(TranslateTransform.XProperty, null);
            _glide.BeginAnimation(TranslateTransform.YProperty, null);
        }

        protected override HitTestResult? HitTestCore(PointHitTestParameters p)
        {
            if (_owner._takes) return _owner._surface.Contains(p.HitPoint + Offset) ? null : base.HitTestCore(p);
            return _owner.TakesInPanel && _owner.OnShape(p.HitPoint.X, p.HitPoint.Y) ? new PointHitTestResult(this, p.HitPoint) : null;
        }
    }
}
