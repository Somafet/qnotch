using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using QNotch.Core;

namespace QNotch.Shell;

/// <summary>
/// Moves a picture theme's parts after what the user moves in the open panel (spec/picture-themes.md, Following): onto the grip of a slider on Home
/// while it is moved, and with the cards in edit mode. One timer, for the way back from a slider, which ends with it. Without a part that follows,
/// nothing here does anything.
/// </summary>
internal sealed class PartFollower
{
    internal const int GlideMs = 150, BackMs = 250, StayMs = 800;

    readonly ShellController _shell;
    readonly NotchWindow _w;
    readonly ThemeParts _parts;
    readonly DispatcherTimer _back = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(StayMs) };
    readonly HashSet<int> _onSlider = [], _placeless = [];
    readonly Dictionary<int, (CardHost Card, Vector Offset)> _rides = [];
    FrameworkElement? _grip;
    HomeView? _watched;
    bool _queued;
    int _ending;

    public PartFollower(ShellController shell, NotchWindow w, ThemeParts parts, EditModeController edit)
    {
        (_shell, _w, _parts) = (shell, w, parts);
        _back.Tick += (_, _) => Back(BackMs);
        w.AddHandler(RangeBase.ValueChangedEvent, new RoutedPropertyChangedEventHandler<double>((_, e) =>
        {
            if (e.OriginalSource is Slider s && (s.IsMouseOver || s.IsMouseCaptureWithin || s.IsKeyboardFocusWithin)) Want(Grip.Of(s));
        }), true);
        w.AddHandler(Grip.MovedEvent, new RoutedEventHandler((_, e) => Want(e.OriginalSource as FrameworkElement)), true);
        shell.EditModeChanged += OnEdit;
        shell.ModeChanged += m => { if (m != ShellMode.Expanded) Back(0); };
        parts.Changed += Forget;
        edit.Lifted += Lift;
        edit.Dropped += Drop;
    }

    /// <summary>A part follows a slider now, or rides a card (for checks).</summary>
    internal bool Following => _onSlider.Count > 0 || _rides.Count > 0 || _back.IsEnabled || _ending > 0;

    bool Has(int part, string key) => _parts.Parts[part] is { Panel: not null } p && p.Follow.ContainsKey(key);

    // ---------- a slider ----------

    /// <summary>The user moves this grip: the parts that follow sliders go onto it after the next layout.</summary>
    void Want(FrameworkElement? grip)
    {
        if (grip is null || !Motion.Enabled || _shell.IsEditMode || _shell.Mode != ShellMode.Expanded || !Enumerable.Range(0, _parts.Parts.Count).Any(i => Has(i, "slider"))) return;
        _grip = grip;
        if (_queued) return;
        _queued = true;
        _w.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Follow);
    }

    void Follow()
    {
        _queued = false;
        if (_grip is not { IsVisible: true } grip || _w.PartsView is not { } layer || Home(grip) is not { } home || _shell.IsEditMode || _shell.Mode != ShellMode.Expanded) return;
        // Only a grip in view: the middle of it within what Home shows.
        var inHome = grip.TransformToAncestor(home).TransformBounds(new Rect(grip.RenderSize));
        if (inHome.Y + inHome.Height / 2 is var middle && (middle < 0 || middle > home.ViewportHeight)) return;
        var r = grip.TransformToAncestor(_w.PanelLayer).TransformBounds(new Rect(grip.RenderSize));
        var any = false;
        for (var i = 0; i < _parts.Parts.Count; i++)
        {
            if (!Has(i, "slider")) continue;
            var part = _parts.Parts[i];
            var left = Math.Clamp(r.X + r.Width / 2 - part.Width / 2.0, 0, NotchWindow.PanelW - part.Width);
            var top = r.Y + r.Height / 2 + part.Panel!.Value.Y;
            var first = _onSlider.Add(i);
            // Without a place of its own (Home scrolled, or no place fits) it appears on the grip and is gone again after.
            if (first && !_w.HasSpot(i)) _placeless.Add(i);
            layer.StandAt(i, new Stand(NotchWindow.SpotOf(part, new Point(left, top))), first && !_placeless.Contains(i) ? GlideMs : 0);
            _parts.SetFollow(i, "slider");
            any = true;
        }
        if (!any) return;
        _back.Stop();
        _back.Start();
    }

    /// <summary>The parts on a slider go back to their places.</summary>
    void Back(int ms)
    {
        _back.Stop();
        foreach (var i in _onSlider)
        {
            _w.PartsView?.StandAt(i, null, _placeless.Contains(i) ? 0 : ms);
            _parts.SetFollow(i, null);
        }
        _onSlider.Clear();
        _placeless.Clear();
    }

    static HomeView? Home(DependencyObject e)
    {
        for (DependencyObject? v = e; v is not null; v = VisualTreeHelper.GetParent(v))
            if (v is HomeView home) return home;
        return null;
    }

    // ---------- the cards in edit mode ----------

    void OnEdit()
    {
        if (!_shell.IsEditMode) { EndRides(BackMs); return; }
        Back(0);
        if (!Motion.Enabled || _w.PartsView is null || CurrentHome() is not { } home) return;
        // Each part that follows cards stays on the card it stands on.
        for (var i = 0; i < _parts.Parts.Count; i++)
        {
            if (!Has(i, "card") || _w.SpotInPanel(i) is not { } spot) continue;
            var middle = spot.X + _parts.Parts[i].Width / 2.0;
            foreach (var h in home.Hosts)
            {
                var at = NotchWindow.LayoutPoint(h, _w.PanelLayer);
                if (middle < at.X || middle >= at.X + h.ActualWidth) continue;
                _rides[i] = (h, spot - at);
                break;
            }
        }
        Watch();
    }

    /// <summary>A card is lifted to be dragged: the parts that follow cards jump onto it.</summary>
    internal void Lift(CardHost h)
    {
        if (!Motion.Enabled || _w.PartsView is null) return;
        for (var i = 0; i < _parts.Parts.Count; i++)
        {
            if (!Has(i, "card")) continue;
            _rides[i] = (h, new Vector((h.ActualWidth - _parts.Parts[i].Width) / 2, _parts.Parts[i].Panel!.Value.Y));
            _parts.SetFollow(i, "card");
        }
        Watch();
    }

    /// <summary>The card was let go: the parts stay on it.</summary>
    internal void Drop()
    {
        foreach (var i in _rides.Keys) _parts.SetFollow(i, null);
    }

    /// <summary>While a part rides a card, every layout puts it there again: a card moved to another slot, Home scrolled, a card got another size.
    /// Lifting, tilting and dragging are the card's transform, which moves the part by itself.</summary>
    void Watch()
    {
        if (_rides.Count == 0) return;
        if (_watched is null && CurrentHome() is { } home) (_watched = home).LayoutUpdated += Restand;
        Restand(null, EventArgs.Empty);
    }

    /// <summary>Puts each riding part on its card as it is laid out now; the card's own transform moves it from there.</summary>
    void Restand(object? sender, EventArgs e)
    {
        if (_w.PartsView is not { } layer || CurrentHome() is not { } home) return;
        foreach (var (i, (h, offset)) in _rides)
        {
            var part = _parts.Parts[i];
            if (Home(h) != home) { layer.StandAt(i, new Stand(default, Hidden: true), 0); continue; }
            var at = NotchWindow.LayoutPoint(h, _w.PanelLayer);
            var pivot = at + new Vector(h.ActualWidth * h.RenderTransformOrigin.X, h.ActualHeight * h.RenderTransformOrigin.Y);
            // Its top edge in view: the middle of it, give or take what lifting and tilting move it.
            var edge = h.TransformToAncestor(home).Transform(new Point(h.ActualWidth / 2, 0)).Y;
            var hidden = edge < -6 || edge > home.ViewportHeight;
            layer.StandAt(i, new Stand(NotchWindow.SpotOf(part, at + offset), h.RenderTransform, NotchWindow.SpotOf(part, pivot), hidden), 0);
        }
    }

    void EndRides(int ms)
    {
        if (_watched is not null) _watched.LayoutUpdated -= Restand;
        _watched = null;
        var ended = _rides.Keys.ToList();
        _rides.Clear();
        foreach (var i in ended) _parts.SetFollow(i, null);
        if (ms == 0) { foreach (var i in ended) _w.PartsView?.StandAt(i, null, 0); return; }
        // Its place in the panel is found again after the cards are laid out without edit mode: until then it stays on the card, so it never blinks.
        _ending++;
        _w.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _ending--;
            foreach (var i in ended) if (!_rides.ContainsKey(i) && i < _parts.Parts.Count) _w.PartsView?.StandAt(i, null, _w.HasSpot(i) ? ms : 0);
        });
    }

    /// <summary>Other parts: what the old ones followed is gone with them.</summary>
    void Forget()
    {
        _back.Stop();
        _onSlider.Clear();
        _placeless.Clear();
        if (_watched is not null) _watched.LayoutUpdated -= Restand;
        _watched = null;
        _rides.Clear();
    }

    HomeView? CurrentHome() => _shell.HomeView;
}
