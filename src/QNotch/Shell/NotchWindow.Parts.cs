using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using QNotch.Core;

namespace QNotch.Shell;

/// <summary>A card of the Home grid's first row, as a part stands on it or inside it: its edges, its title and what its body shows, in the panel.</summary>
internal readonly record struct CardEdge(double Left, double Right, double Top, Rect Title, double Bottom = double.NaN, Lazy<List<Rect>>? Shows = null);

/// <summary>The room a picture theme keeps free at the ends of the pill, and its parts (spec/picture-themes.md). Without one nothing here does anything.</summary>
public partial class NotchWindow
{
    ThemeParts? _parts;
    PartsLayer? _partsLayer;
    Point?[] _spots = [];
    bool _spotsStale = true;
    // Where each part last stood inside a card (its left in the panel), so it keeps that place while it fits.
    int?[] _insideAt = [];
    bool _watchingInside;
    /// <summary>The visible pixels of an inside part keep this far from its card's sides and bottom.</summary>
    const int InsideMargin = 8;

    /// <summary>The first row's cards. None while Home does not show, is scrolled or is being edited.</summary>
    internal Func<IReadOnlyList<CardEdge>>? FindCards { get; set; }
    /// <summary>What draws the parts. What hangs out of the pill takes the pointer for it.</summary>
    internal PartsLayer? PartsView => _partsLayer;

    internal static Thickness PillMargin(PillPlan plan) => new(PictureTheme.MarginStart + plan.Start, 0, PictureTheme.MarginEnd + plan.End, 1);
    internal static Thickness PeekMargin(PillPlan plan) => new(PictureTheme.MarginStart + 4 + plan.Start, 0, PictureTheme.MarginEnd + 4 + plan.End, 1);

    /// <summary>Keeps this room free in the pill.</summary>
    internal void SetPillRoom(PillPlan plan)
    {
        PillStrip.Margin = PillMargin(plan);
        PeekStrip.Margin = PeekMargin(plan);
        InvalidatePill(exact: true);
    }

    internal void ShowParts(ThemeParts parts)
    {
        _parts = parts;
        _partsLayer = new PartsLayer(parts, () => { _spotsStale = true; _insideAt = []; SyncParts(); }, SyncParts, panel: true);
        _partsLayer.WatchPointer(this);
        Root.Children.Insert(Root.Children.IndexOf(Surface) + 1, _partsLayer);
    }

    /// <summary>The part has a place in the open panel now.</summary>
    internal bool HasSpot(int part) => part < _spots.Length && _spots[part] is not null;

    /// <summary>The part's place in the open panel, from the panel's left and top, or null.</summary>
    internal Point? SpotInPanel(int part) => HasSpot(part) && _spots[part] is { } spot ? new Point(spot.X + (_parts!.Parts[part].FromEnd ? PanelW : 0), spot.Y) : null;

    /// <summary>A point in the panel (from its left and top) as a part's place counts it: x from the side the part counts from.</summary>
    internal static Point SpotOf(ThemePart part, Point inPanel) => new(inPanel.X - (part.FromEnd ? PanelW : 0), inPanel.Y);

    /// <summary>Something in the panel moved, came or went: looks again where the parts can stand, after the next layout.</summary>
    internal void MovePartSpots()
    {
        if (_partsLayer is not { Count: > 0 }) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { _spotsStale = true; SyncParts(); });
    }

    /// <summary>In step with the surface: called wherever that gets another size or place.</summary>
    void SyncParts()
    {
        if (_partsLayer is not { Count: > 0 } layer || Root.ActualWidth == 0) return;
        var shown = _gameBar || _covered ? Visibility.Hidden : Visibility.Visible;
        if (layer.Visibility != shown) layer.Visibility = shown;
        if (shown != Visibility.Visible) return;
        var open = Clamp01(_open); // the spring past the end moves the surface, not what is in the panel
        var resting = _open == 0 && !_animating;
        if (resting && _watchingInside) WatchInside(false);
        var w = resting && Surface.ActualWidth > 0 ? Surface.ActualWidth * SurfaceSquash.ScaleX : Lerp(_pillW, PanelW, open);
        if (!resting && _spotsStale) FindSpots();
        layer.Place(new Rect((Root.ActualWidth - w) / 2 + Fit(_shift, w), 0, w, Surface.ActualHeight), open, 1 - _tuck, _spots);
    }

    /// <summary>Each part's place in the panel from its side and from the top, or null when there is none (spec/picture-themes.md, In the panel).</summary>
    void FindSpots()
    {
        _spotsStale = false;
        var parts = _parts!.Parts;
        _spots = new Point?[parts.Count];
        if (_insideAt.Length != parts.Count) _insideAt = new int?[parts.Count];
        var inside = false;
        if (FindCards?.Invoke() is { Count: > 0 } cards)
        {
            var header = Header().ToList();
            for (var i = 0; i < parts.Count; i++)
            {
                if (parts[i] is not { Panel: { } place } part) continue;
                var (side, shape) = (part.FromEnd ? (int)PanelW : 0, _parts.Shape(i));
                var wish = side + place.X;
                // Its own place on a card's edge, or the nearest one beside it where it is in nothing's way.
                var spot = Nearest(wish, Fits);
                // With no room on the edge: inside a card, where it stood before if it still fits there.
                if (spot is null && part.Inside is not null)
                {
                    var bounds = Bounds(shape);
                    spot = _insideAt[i] is { } kept && InsideTop(part, shape, bounds, kept, cards) is { } top ? (kept, top) : Nearest(wish, left => InsideTop(part, shape, bounds, left, cards));
                    _insideAt[i] = spot?.Left;
                    inside |= spot is not null;
                }
                else _insideAt[i] = null;
                if (spot is { } s) _spots[i] = new(s.Left - side, s.Top);

                double? Fits(int left)
                {
                    if (left < 0 || left + part.Width > PanelW) return null;
                    var middle = left + part.Width / 2.0;
                    foreach (var card in cards)
                        // A card's controls are in its body, which starts further below its edge than a part reaches (checked).
                        if (middle >= card.Left && middle < card.Right)
                            return card.Top + place.Y is var top and >= 0 && !Covers(shape, new(left, top), card.Title) && !header.Exists(r => Covers(shape, new(left, top), r)) ? top : null;
                    return null;
                }
            }
        }
        WatchInside(inside);
    }

    /// <summary>The place nearest to <paramref name="wish"/> where <paramref name="fits"/> gives a top: the left one when both are as near.</summary>
    static (int Left, double Top)? Nearest(int wish, Func<int, double?> fits)
    {
        for (var step = 0; step <= PanelW; step++)
        {
            if (fits(wish - step) is { } before) return (wish - step, before);
            if (fits(wish + step) is { } after) return (wish + step, after);
        }
        return null;
    }

    /// <summary>The part's top when its left is at <paramref name="left"/> inside a card of the first row, or null where it does not fit there
    /// (spec/picture-themes.md, Inside a card).</summary>
    static double? InsideTop(ThemePart part, bool[,] shape, Rect bounds, int left, IReadOnlyList<CardEdge> cards)
    {
        if (left < 0 || left + part.Width > PanelW) return null;
        foreach (var card in cards)
        {
            if (left + bounds.Left < card.Left + InsideMargin || left + bounds.Right > card.Right - InsideMargin) continue;
            var top = card.Top + part.Inside!.Value;
            var at = new Point(left, top);
            return top + bounds.Bottom <= card.Bottom - InsideMargin && !Covers(shape, at, card.Title) && card.Shows?.Value.Exists(r => Covers(shape, at, r)) != true ? top : null;
        }
        return null;
    }

    /// <summary>Where the visible pixels of <paramref name="shape"/> are.</summary>
    static Rect Bounds(bool[,] shape)
    {
        int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
        for (var y = 0; y < shape.GetLength(1); y++)
            for (var x = 0; x < shape.GetLength(0); x++)
                if (shape[x, y]) (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
        return right < 0 ? new Rect() : new Rect(left, top, right - left + 1, bottom - top + 1);
    }

    /// <summary>While a part stands inside a card in the open panel, each layout looks whether it still fits there.</summary>
    void WatchInside(bool on)
    {
        if (on == _watchingInside) return;
        _watchingInside = on;
        if (on) PanelLayer.LayoutUpdated += CheckInside;
        else PanelLayer.LayoutUpdated -= CheckInside;
    }

    /// <summary>Something the card shows would be covered, or the card moved: the parts look for their places again, at once.</summary>
    void CheckInside(object? sender, EventArgs e)
    {
        if (_spotsStale || _parts is null || _open != 1 || _animating) return;
        var cards = FindCards?.Invoke() ?? [];
        for (var i = 0; i < _insideAt.Length && i < _spots.Length; i++)
        {
            if (_insideAt[i] is not { } left || _spots[i] is not { } spot) continue;
            var shape = _parts.Shape(i);
            if (InsideTop(_parts.Parts[i], shape, Bounds(shape), left, cards) is { } top && Math.Abs(top - spot.Y) < 0.5) continue;
            MovePartSpots();
            return;
        }
    }

    /// <summary>The header's texts, tabs and buttons, in the panel.</summary>
    IEnumerable<Rect> Header()
    {
        foreach (var e in new FrameworkElement[] { ProfileArea, TabsArea, PanelActions })
        {
            // The profile's column is wider than what is in it.
            var width = e == ProfileArea ? Math.Min(e.ActualWidth, Math.Max(0, e.DesiredSize.Width - e.Margin.Left - e.Margin.Right)) : e.ActualWidth;
            yield return new Rect(LayoutPoint(e, PanelLayer), new Size(width, e.ActualHeight));
        }
    }

    /// <summary>Where an element is laid out inside an ancestor, whatever an animation does to it now.</summary>
    internal static Point LayoutPoint(Visual e, Visual ancestor)
    {
        var at = new Vector();
        for (DependencyObject? v = e; v is Visual visual && v != ancestor; v = VisualTreeHelper.GetParent(v)) at += VisualTreeHelper.GetOffset(visual);
        return (Point)at;
    }

    /// <summary>Whether a visible pixel of <paramref name="shape"/> at <paramref name="at"/> is over <paramref name="other"/>.</summary>
    static bool Covers(bool[,] shape, Point at, Rect other)
    {
        if (other.IsEmpty || other.Width <= 0 || other.Height <= 0) return false;
        int right = Math.Min(shape.GetLength(0), (int)Math.Ceiling(other.Right - at.X)), bottom = Math.Min(shape.GetLength(1), (int)Math.Ceiling(other.Bottom - at.Y));
        for (var y = Math.Max(0, (int)Math.Floor(other.Y - at.Y)); y < bottom; y++)
            for (var x = Math.Max(0, (int)Math.Floor(other.X - at.X)); x < right; x++)
                if (shape[x, y]) return true;
        return false;
    }
}
