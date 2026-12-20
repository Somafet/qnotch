using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;

namespace QNotch.Shell;

/// <summary>
/// Draws a picture theme's parts over one pill (spec/picture-themes.md, Parts). Each is drawn once per picture; after that only its place and opacity change.
/// What hangs out of a resting pill takes the pointer like the pill; all the rest lets it through to what is under it.
/// </summary>
internal sealed class PartsLayer : FrameworkElement
{
    readonly ThemeParts _parts;
    readonly VisualCollection _visuals;
    readonly Action _place;
    Rect _surface;
    bool _takes;

    /// <param name="place">Calls <see cref="Place"/> with the pill's shape now.</param>
    public PartsLayer(ThemeParts parts, Action place)
    {
        (_parts, _place, _visuals) = (parts, place, new(this));
        parts.Changed += Rebuild;
        parts.Repainted += Repaint;
        Rebuild();
    }

    /// <summary>The window is gone: the parts are the app's and stay.</summary>
    public void Detach()
    {
        _parts.Changed -= Rebuild;
        _parts.Repainted -= Repaint;
        _visuals.Clear();
    }

    public int Count => _visuals.Count;
    protected override int VisualChildrenCount => _visuals.Count;
    protected override Visual GetVisualChild(int index) => _visuals[index];
    protected override AutomationPeer? OnCreateAutomationPeer() => null; // decoration

    void Rebuild()
    {
        _visuals.Clear();
        for (var i = 0; i < _parts.Parts.Count; i++)
        {
            _visuals.Add(new Picture(this));
            Draw(i);
        }
        _place();
    }

    void Repaint(int part, bool settled) => Draw(part);

    void Draw(int part)
    {
        using var dc = ((Picture)_visuals[part]).RenderOpen();
        if (_parts.Picture(part) is { } picture) dc.DrawImage(picture, new Rect(0, 0, _parts.Parts[part].Width, _parts.Parts[part].Height));
    }

    /// <summary>Puts the parts where they belong.</summary>
    /// <param name="surface">The pill or the panel, or what is between them, in this element.</param>
    /// <param name="open">0 = the pill, 1 = the panel.</param>
    /// <param name="shown">How much of the pill's content shows: 1, or 0 for the thin line.</param>
    /// <param name="spots">Each part's place in the panel, from the side and the top; null where it has none.</param>
    public void Place(Rect surface, double open, double shown, IReadOnlyList<Point?> spots)
    {
        (_surface, _takes) = (surface, open == 0 && shown > 0);
        var dpi = VisualTreeHelper.GetDpi(this);
        for (var i = 0; i < _visuals.Count; i++)
        {
            var (part, visual) = (_parts.Parts[i], (Picture)_visuals[i]);
            var side = part.FromEnd ? surface.Right : surface.Left;
            var at = new Vector(side + part.X, surface.Top + part.Y);
            var opacity = shown;
            if (open > 0)
            {
                if (i < spots.Count && spots[i] is { } spot) at = new(side + part.X + (spot.X - part.X) * open, surface.Top + part.Y + (spot.Y - part.Y) * open);
                else opacity *= 1 - Math.Min(1, open / 0.3); // with the pill's content
            }
            // At rest on whole pixels, so the picture stays sharp.
            if (open is 0 or 1) at = new(Math.Round(at.X * dpi.DpiScaleX) / dpi.DpiScaleX, Math.Round(at.Y * dpi.DpiScaleY) / dpi.DpiScaleY);
            if (visual.Offset != at) visual.Offset = at;
            if (visual.Opacity != opacity) visual.Opacity = opacity;
        }
    }

    /// <summary>Where a part is drawn now, and how opaque (for checks).</summary>
    internal (Rect Place, double Opacity) At(int part) =>
        (new(new Point(_visuals[part] is Picture v ? v.Offset.X : 0, ((Picture)_visuals[part]).Offset.Y), new Size(_parts.Parts[part].Width, _parts.Parts[part].Height)), ((Picture)_visuals[part]).Opacity);

    sealed class Picture : DrawingVisual
    {
        readonly PartsLayer _owner;

        public Picture(PartsLayer owner)
        {
            _owner = owner;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        }

        protected override HitTestResult? HitTestCore(PointHitTestParameters p) =>
            _owner._takes && !_owner._surface.Contains(p.HitPoint + Offset) ? base.HitTestCore(p) : null;
    }
}
