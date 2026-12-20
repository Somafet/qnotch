using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace QNotch.Shell;

/// <summary>
/// Which grip on Home the user is moving now, for a picture theme's part that follows it (spec/picture-themes.md, Following).
/// WPF sliders say so by themselves; a control of its own, such as the song's position, raises <see cref="MovedEvent"/>.
/// </summary>
public static class Grip
{
    /// <summary>A grip the user is moving now. Its source is the grip itself.</summary>
    public static readonly RoutedEvent MovedEvent = EventManager.RegisterRoutedEvent("Moved", RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(Grip));

    /// <summary>The user moves <paramref name="grip"/> with the pointer: a part may follow it.</summary>
    public static void Moved(UIElement grip) => grip.RaiseEvent(new RoutedEventArgs(MovedEvent, grip));

    /// <summary>The grip of a slider: the thumb of its track.</summary>
    internal static FrameworkElement? Of(Slider s) => (s.Template?.FindName("PART_Track", s) as Track)?.Thumb;
}
