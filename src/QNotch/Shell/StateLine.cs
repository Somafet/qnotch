using System.Windows;
using System.Windows.Controls;
using QNotch.Theme;

namespace QNotch.Shell;

/// <summary>The pill's content with a style that shows one thing at a time (spec/picture-themes.md, The pill): the clock, then the icon and the text of the state.</summary>
internal sealed class StateLine : StackPanel, IDisposable
{
    /// <summary>The longest text before it is cut.</summary>
    public const double MaxText = 150;

    readonly PillStates _states;
    readonly CachedText _clock = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, MinWidth = 36, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _icon = UiKit.Glyph("", 12, "AccentBrush");
    readonly TextBlock _text = new() { MaxWidth = MaxText, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };

    public StateLine(PillStates states)
    {
        _states = states;
        Orientation = Orientation.Horizontal;
        VerticalAlignment = _icon.VerticalAlignment = VerticalAlignment.Center;
        Children.Add(_clock);
        Children.Add(_icon);
        Children.Add(_text);
        states.Changed += Show;
        Show();
    }

    void Show()
    {
        _clock.Text = _states.Clock;
        _clock.Visibility = _states.Clock.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        (_icon.Text, _text.Text) = (_states.Glyph, _states.Text);
        // What waits for the user is in the warning color, as in the segments.
        var waits = _states.State == "agent-waiting";
        _icon.SetResourceReference(TextBlock.ForegroundProperty, waits ? "WarningBrush" : "AccentBrush");
        _text.SetResourceReference(TextBlock.ForegroundProperty, waits ? "WarningBrush" : "TextPrimaryBrush");
    }

    public void Dispose() => _states.Changed -= Show;
}
