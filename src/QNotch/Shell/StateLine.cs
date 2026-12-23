using System.Windows;
using System.Windows.Controls;
using QNotch.Modules;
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

    readonly IDisposable? _cells;
    readonly FrameworkElement _time;
    readonly FramedBorder? _fallback;
    PillCell[]? _shown;
    public bool Agents => _cells is not null;

    public StateLine(PillStates states, bool agents = false)
    {
        _states = states;
        Orientation = Orientation.Horizontal;
        VerticalAlignment = _icon.VerticalAlignment = VerticalAlignment.Center;
        if (agents)
        {
            _clock.Margin = default;
            _time = Cell(_clock);
            _time.Margin = new Thickness(0, 0, 4, 0);
            _fallback = Cell(new StackPanel { Orientation = Orientation.Horizontal, Children = { _icon, _text } });
            Children.Add(_time);
            Children.Add(_fallback);
            _cells = states.Watch<PillCell[]?>("agents", ShowCells);
        }
        else
        {
            Children.Add(_time = _clock);
            Children.Add(_icon);
            Children.Add(_text);
        }
        states.Changed += Show;
        Show();
    }

    static FramedBorder Cell(FrameworkElement content, bool waiting = false)
    {
        content.HorizontalAlignment = HorizontalAlignment.Center;
        var cell = new FramedBorder
        {
            Child = content, Slot = waiting ? "accent" : "control",
            Height = 30, MinWidth = 58, Padding = new Thickness(10, 0, 10, 0), CornerRadius = new CornerRadius(6),
        };
        cell.SetResourceReference(Border.BackgroundProperty, waiting ? "AccentBrush" : "ControlBrush");
        return cell;
    }

    void ShowCells(PillCell[]? cells)
    {
        if (ReferenceEquals(cells, _shown)) return;
        _shown = cells;
        if (Children.Count > 2) Children.RemoveRange(2, Children.Count - 2);
        _fallback!.Visibility = cells is { Length: > 0 } ? Visibility.Collapsed : Visibility.Visible;
        if (cells is null) return;
        foreach (var item in cells)
        {
            var label = new TextBlock
            {
                Text = item.Done ? "\u2713 " + item.Label : item.Label, FontSize = 13, FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 52,
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, item.Waiting ? "OnAccentBrush" : "TextPrimaryBrush");
            var cell = Cell(label, item.Waiting);
            if (Children.Count > 2) cell.Margin = new Thickness(4, 0, 0, 0);
            Children.Add(cell);
        }
    }

    void Show()
    {
        _clock.Text = _states.Clock;
        _time.Visibility = _states.Clock.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        (_icon.Text, _text.Text) = (_states.Glyph, _states.Text);
        // What waits for the user is in the warning color, as in the segments.
        var waits = _states.State == "agent-waiting";
        _icon.SetResourceReference(TextBlock.ForegroundProperty, waits ? "WarningBrush" : "AccentBrush");
        _text.SetResourceReference(TextBlock.ForegroundProperty, waits ? "WarningBrush" : "TextPrimaryBrush");
    }

    public void Dispose()
    {
        _states.Changed -= Show;
        _cells?.Dispose();
    }
}
