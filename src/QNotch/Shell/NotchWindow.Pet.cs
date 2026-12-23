using System.Windows;
using System.Windows.Media;
using QNotch.Core;

namespace QNotch.Shell;

/// <summary>The pet's place on the pill and in the panel (spec/pets.md, Where it sits). Without one nothing here does anything.</summary>
public partial class NotchWindow
{
    /// <summary>The pill's margins around its content without a pet (NotchWindow.xaml), and what a peek has more.</summary>
    const double MarginStart = 16, MarginEnd = 18, PeekMore = 4;
    /// <summary>The tab strip keeps this far from the pet.</summary>
    const double PetGap = 10;

    PetLayer? _petLayer;

    /// <summary>A card of Home is under the pet's place now, so it needs no ledge.</summary>
    internal Func<bool>? CardUnderPet { get; set; }
    /// <summary>What draws the pet. What hangs out of the pill takes the pointer for it.</summary>
    internal PetLayer? PetView => _petLayer;

    /// <summary>The pill's content begins where the pet's box ends.</summary>
    internal static Thickness PillMargin(Pet? pet) => new(pet is null ? MarginStart : PetLayer.PillLeft + pet.Width, 0, MarginEnd, 1);
    internal static Thickness PeekMargin(Pet? pet) => new(PillMargin(pet).Left + PeekMore, 0, MarginEnd + PeekMore, 1);

    /// <summary>Makes room for the pet in the pill, and in the panel's header in place of the profile and the date.</summary>
    internal void SetPetRoom(Pet? pet)
    {
        PillStrip.Margin = PillMargin(pet);
        PeekStrip.Margin = PeekMargin(pet);
        ProfileArea.Visibility = pet is null ? Visibility.Visible : Visibility.Collapsed;
        ProfileColumn.MinWidth = pet is null ? 0 : Math.Ceiling(pet.Width * pet.PanelScale) + PetGap;
        InvalidatePill(exact: true);
    }

    internal void ShowPet(PetState pet)
    {
        _petLayer = new PetLayer(pet, SyncPet, panel: true);
        _petLayer.WatchPointer(this);
        Root.Children.Insert(Root.Children.IndexOf(Surface) + 1, _petLayer);
    }

    /// <summary>In step with the surface: called wherever that gets another size or place, and when a card comes or goes under the pet.</summary>
    internal void SyncPet()
    {
        if (_petLayer is not { } layer || Root.ActualWidth == 0) return;
        var shown = _gameBar || _covered ? Visibility.Hidden : Visibility.Visible;
        if (layer.Visibility != shown) layer.Visibility = shown;
        if (shown != Visibility.Visible) return;
        var open = Clamp01(_open); // the spring past the end moves the surface, not what is in the panel
        var w = _open == 0 && !_animating && Surface.ActualWidth > 0 ? Surface.ActualWidth * SurfaceSquash.ScaleX : Lerp(_pillW, PanelW, open);
        layer.Place(new Rect((Root.ActualWidth - w) / 2 + Fit(_shift, w), 0, w, Surface.ActualHeight), open, 1 - _tuck, open > 0 && CardUnderPet?.Invoke() == true);
    }

    /// <summary>Where an element is laid out inside an ancestor, whatever an animation does to it now.</summary>
    internal static Point LayoutPoint(Visual e, Visual ancestor)
    {
        var at = new Vector();
        for (DependencyObject? v = e; v is Visual visual && v != ancestor; v = VisualTreeHelper.GetParent(v)) at += VisualTreeHelper.GetOffset(visual);
        return (Point)at;
    }
}
