using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using QNotch.Core;

namespace QNotch.Shell;

/// <summary>
/// Moves the pet after what the user moves in the open panel (spec/pets.md, Following): onto the grip of a slider on Home or the Media tab while it is
/// moved, and with a card dragged in edit mode. One timer, for the way back from a slider, which ends with it. Without a pet that follows, nothing
/// here does anything.
/// </summary>
internal sealed class PetFollower
{
    internal const int GlideMs = 150, BackMs = 250, StayMs = 800;
    static readonly string[] SliderTabs = ["home", "media"];

    readonly ShellController _shell;
    readonly NotchWindow _w;
    readonly PetState _state;
    readonly DispatcherTimer _back = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(StayMs) };
    FrameworkElement? _grip;
    CardHost? _card;
    HomeView? _watched;
    bool _queued, _onSlider;

    public PetFollower(ShellController shell, NotchWindow w, PetState state, EditModeController edit)
    {
        (_shell, _w, _state) = (shell, w, state);
        _back.Tick += (_, _) => LeaveSlider(BackMs);
        w.AddHandler(RangeBase.ValueChangedEvent, new RoutedPropertyChangedEventHandler<double>((_, e) =>
        {
            if (e.OriginalSource is Slider s && (s.IsMouseOver || s.IsMouseCaptureWithin || s.IsKeyboardFocusWithin)) Want(Grip.Of(s));
        }), true);
        w.AddHandler(Grip.MovedEvent, new RoutedEventHandler((_, e) => Want(e.OriginalSource as FrameworkElement)), true);
        shell.EditModeChanged += () => { if (shell.IsEditMode) LeaveSlider(0); else LeaveCard(BackMs); };
        shell.ModeChanged += m => { if (m != ShellMode.Expanded) Leave(); };
        shell.TabChanged += _ => Leave();
        state.Changed += Leave;
        edit.Lifted += Lift;
        edit.Dropped += Drop;
    }

    /// <summary>It follows a slider now, or rides a card (for checks).</summary>
    internal bool Following => _onSlider || _card is not null || _back.IsEnabled;

    bool Has(string key) => _state.Pet?.Follow.ContainsKey(key) == true;

    /// <summary>At its place again, at once.</summary>
    void Leave()
    {
        LeaveSlider(0);
        LeaveCard(0);
        _w.PetView?.StandAt(null, 0); // also on its way back from an earlier one
    }

    // ---------- a slider ----------

    /// <summary>The user moves this grip: the pet goes onto it after the next layout.</summary>
    void Want(FrameworkElement? grip)
    {
        if (grip is null || !Has("slider") || !Motion.Enabled || _shell.IsEditMode || _shell.Mode != ShellMode.Expanded || !SliderTabs.Contains(_shell.ActiveTab)) return;
        _grip = grip;
        if (_queued) return;
        _queued = true;
        _w.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Follow);
    }

    void Follow()
    {
        _queued = false;
        if (_grip is not { IsVisible: true } grip || _w.PetView is not { } layer || _state.Pet is not { } pet || !Has("slider") || _shell.IsEditMode || _shell.Mode != ShellMode.Expanded) return;
        if (!grip.IsDescendantOf(_w.TabHost) || !InView(grip)) return;
        var r = grip.TransformToAncestor(_w.PanelLayer).TransformBounds(new Rect(grip.RenderSize));
        // Its feet on the top of the track: 4 high for a slider, 6 for the song's position while it is moved.
        var track = grip is Thumb ? 2 : 3;
        var (width, feet) = (pet.Width * pet.PanelScale, pet.Feet * pet.PanelScale);
        var at = new Point(Math.Clamp(r.X + r.Width / 2 - width / 2, 0, NotchWindow.PanelW - width), r.Y + r.Height / 2 - track - feet);
        layer.StandAt(new Stand(at), _onSlider ? 0 : GlideMs);
        _onSlider = true;
        _state.SetFollow("slider");
        _back.Stop();
        _back.Start();
    }

    /// <summary>The middle of the grip is within every scroller around it.</summary>
    static bool InView(FrameworkElement grip)
    {
        for (var v = VisualTreeHelper.GetParent(grip); v is not null; v = VisualTreeHelper.GetParent(v))
        {
            if (v is not ScrollViewer scroller) continue;
            var y = grip.TransformToAncestor(scroller).Transform(new Point(0, grip.ActualHeight / 2)).Y;
            if (y < 0 || y > scroller.ViewportHeight) return false;
        }
        return true;
    }

    void LeaveSlider(int ms)
    {
        _back.Stop();
        if (!_onSlider) return;
        _onSlider = false;
        _w.PetView?.StandAt(null, ms);
        _state.SetFollow(null);
    }

    // ---------- a card in edit mode ----------

    /// <summary>A card is lifted to be dragged: the pet jumps onto it.</summary>
    internal void Lift(CardHost card)
    {
        if (!Has("card") || !Motion.Enabled || _w.PetView is null) return;
        _card = card;
        _state.SetFollow("card");
        if (_watched is null && _shell.HomeView is { } home) (_watched = home).LayoutUpdated += Restand;
        Restand(null, EventArgs.Empty);
    }

    /// <summary>The card was let go: the pet stays on it.</summary>
    internal void Drop() => _state.SetFollow(null);

    /// <summary>While it rides a card, every layout puts it there again: a card moved to another slot, Home scrolled, a card got another size.
    /// Lifting, tilting and dragging are the card's transform, which moves the pet by itself.</summary>
    void Restand(object? sender, EventArgs e)
    {
        if (_card is not { } card || _state.Pet is not { } pet || _w.PetView is not { } layer || _shell.HomeView is not { } home) return;
        if (!card.IsDescendantOf(home)) { layer.StandAt(new Stand(default, Hidden: true), 0); return; }
        var (width, feet) = (pet.Width * pet.PanelScale, pet.Feet * pet.PanelScale);
        var at = NotchWindow.LayoutPoint(card, _w.PanelLayer);
        var pivot = at + new Vector(card.ActualWidth * card.RenderTransformOrigin.X, card.ActualHeight * card.RenderTransformOrigin.Y);
        // Its top edge in view: the middle of it, give or take what lifting and tilting move it.
        var edge = card.TransformToAncestor(home).Transform(new Point(card.ActualWidth / 2, 0)).Y;
        layer.StandAt(new Stand(at + new Vector((card.ActualWidth - width) / 2, -feet), card.RenderTransform, pivot, edge < -6 || edge > home.ViewportHeight), 0);
    }

    void LeaveCard(int ms)
    {
        if (_watched is not null) _watched.LayoutUpdated -= Restand;
        _watched = null;
        if (_card is null) return;
        _card = null;
        _w.PetView?.StandAt(null, ms);
        _state.SetFollow(null);
    }
}
