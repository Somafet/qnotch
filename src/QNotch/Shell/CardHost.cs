using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using QNotch.Modules;

namespace QNotch.Shell;

/// <summary>
/// Chrome around a Home card (title, order badge, hover state). One instance per visible card, reused across reorders.
/// Edit mode: the EditMode module may set RenderTransform / attach drag behaviour on the host. Do not set Content here.
/// </summary>
public sealed class CardHost : ContentControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(CardHost), new(""));
    public static readonly DependencyProperty OrderNumberProperty = DependencyProperty.Register(nameof(OrderNumber), typeof(int), typeof(CardHost), new(0));
    public static readonly DependencyProperty IsEditModeProperty = DependencyProperty.Register(nameof(IsEditMode), typeof(bool), typeof(CardHost), new(false));

    /// <summary>Set by Edit mode while the card is dragged: accent border instead of a shadow (an effect is drawn again with every frame).</summary>
    public static readonly DependencyProperty IsLiftedProperty = DependencyProperty.Register(nameof(IsLifted), typeof(bool), typeof(CardHost), new(false));

    static CardHost() => DefaultStyleKeyProperty.OverrideMetadata(typeof(CardHost), new FrameworkPropertyMetadata(typeof(CardHost)));

    readonly CardLayout _layout;

    public CardHost(CardDescriptor descriptor, CardLayout layout)
    {
        _layout = layout;
        Descriptor = descriptor;
        Title = descriptor.Title;
        System.Windows.Automation.AutomationProperties.SetAutomationId(this, "card-" + descriptor.Id);
    }

    /// <summary>The title's text, inside <paramref name="ancestor"/>.</summary>
    internal Rect TitleIn(System.Windows.Media.Visual ancestor) => GetTemplateChild("TitleText") is FrameworkElement t
        ? new Rect(NotchWindow.LayoutPoint(t, ancestor), new Size(Math.Min(t.DesiredSize.Width, t.ActualWidth), t.ActualHeight)) : Rect.Empty;

    /// <summary>What the card's body shows, inside <paramref name="ancestor"/>: text, pictures, controls and whatever else is drawn there, cut to
    /// what is in view. Not the card's own background and frame (spec/picture-themes.md, Inside a card).</summary>
    internal List<Rect> ShowsIn(Visual ancestor)
    {
        var found = new List<Rect>();
        // The body sits in a presenter in a border that cuts it.
        if (Content is not Visual body || VisualTreeHelper.GetParent(body) is not Visual presenter || VisualTreeHelper.GetParent(presenter) is not FrameworkElement cut) return found;
        Walk(body, new Rect(NotchWindow.LayoutPoint(cut, ancestor), cut.RenderSize));
        return found;

        void Walk(Visual v, Rect within)
        {
            // Its own setting, not IsVisible: while the panel opens, what holds the cards may not show yet.
            if (v is UIElement { Visibility: not Visibility.Visible } or UIElement { Opacity: 0 }) return;
            var at = NotchWindow.LayoutPoint(v, ancestor);
            if (v is FrameworkElement f)
            {
                var own = new Rect(at, f.RenderSize);
                // A control counts whole, also where it is clear: it takes the pointer there.
                if (f is ButtonBase or RangeBase or TextBoxBase or Selector or PasswordBox) { Add(own, within); return; }
                if (Shows(f switch { Border b => b.Background, Panel p => p.Background, Control c => c.Background, _ => null })
                    || f is Border { BorderThickness: var t } edged && t.Left + t.Top + t.Right + t.Bottom > 0 && Shows(edged.BorderBrush))
                {
                    Add(own, within);
                    return;
                }
                if (f.ClipToBounds || f is ScrollContentPresenter) within.Intersect(own);
            }
            // Text, pictures, shapes and drawings. What a border, panel or control draws itself is its background, above.
            if (v is not (Border or Panel or Control) && VisualTreeHelper.GetContentBounds(v) is { IsEmpty: false } drawn)
                Add(new Rect(at + (Vector)drawn.Location, drawn.Size), within);
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(v); i++)
                if (VisualTreeHelper.GetChild(v, i) is Visual child) Walk(child, within);
        }

        void Add(Rect r, Rect within)
        {
            r.Intersect(within);
            if (!r.IsEmpty && r.Width > 0 && r.Height > 0) found.Add(r);
        }

        static bool Shows(Brush? b) => b is not null && b.Opacity > 0 && b is not SolidColorBrush { Color.A: 0 };
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        SyncSize();
    }

    internal void SyncSize()
    {
        if (Descriptor.SupportedSizes.Count < 2) return;
        foreach (var (part, direction) in new[] { ("ResizeLeft", -1), ("ResizeRight", 1) })
            if (GetTemplateChild(part) is ContentControl slot)
            {
                slot.Content ??= new CardResizeHandle(this, _layout, direction);
                if (slot.Content is CardResizeHandle handle) handle.SyncSize();
            }
    }

    public CardDescriptor Descriptor { get; }
    public string CardId => Descriptor.Id;
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    /// <summary>Fixed 1-based position of this card in the full (including hidden) order. Shown as a badge in Edit mode.</summary>
    public int OrderNumber { get => (int)GetValue(OrderNumberProperty); set => SetValue(OrderNumberProperty, value); }
    public bool IsLifted { get => (bool)GetValue(IsLiftedProperty); set => SetValue(IsLiftedProperty, value); }
    public bool IsEditMode { get => (bool)GetValue(IsEditModeProperty); set => SetValue(IsEditModeProperty, value); }
}
