using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using QNotch.Core;
using QNotch.Modules;

namespace QNotch.Shell;

/// <summary>
/// The pill and glance segments, built into one display's strips (the notch window's or a <see cref="Satellite"/>'s). Pill: PillLeft segments,
/// then PillRight segments, each by Order. The shell owns the margins; a collapsed segment drops its margin, so nothing needs a wrapper.
/// </summary>
internal sealed class SegmentStrips : IDisposable
{
    static readonly DependencyPropertyDescriptor Visible = DependencyPropertyDescriptor.FromProperty(UIElement.VisibilityProperty, typeof(UIElement));
    readonly Panel _pill, _glance;
    readonly WindowsPresentationSettings _presentation;
    readonly Action<bool> _glanceChanged;
    readonly List<(SegmentDescriptor D, FrameworkElement View, Border Host)> _segments = [];

    /// <param name="glanceChanged">Whether any glance segment shows, now and after every change.</param>
    public SegmentStrips(Registry<SegmentDescriptor> segments, WindowsPresentationSettings presentation, Panel pill, Panel glance, Action<bool> glanceChanged)
    {
        (_pill, _glance, _presentation, _glanceChanged) = (pill, glance, presentation, glanceChanged);
        foreach (var slot in new[] { SegmentSlot.PillLeft, SegmentSlot.PillRight, SegmentSlot.Glance })
            foreach (var d in segments.Items)
                if (d.Slot == slot && SegmentHost.Build(d) is { } view) Add(d, view);
        if (pill.Children.Count > 0) ((FrameworkElement)pill.Children[^1]).Margin = new Thickness(0);
        Sync();
    }

    void Add(SegmentDescriptor d, FrameworkElement view)
    {
        var host = new Border { Child = view, Tag = d.Id };
        if (d.Slot == SegmentSlot.Glance) _glance.Children.Add(host);
        else
        {
            view.Margin = new Thickness(0);
            host.Margin = new Thickness(0, 0, d.Slot == SegmentSlot.PillLeft ? 18 : 12, 0);
            _pill.Children.Add(host);
        }
        _segments.Add((d, view, host));
        // Hooked once per element: no polling. The descriptor keeps a hooked element alive until Dispose.
        Visible.AddValueChanged(view, OnVisible);
    }

    void OnVisible(object? sender, EventArgs e) => Sync();

    /// <summary>Applies every segment's visibility, and the gap between the visible glance segments.</summary>
    public void Sync()
    {
        foreach (var (d, view, host) in _segments)
            host.Visibility = (d.Presented is not null || _presentation.SegmentVisible(d.Id)) && view.Visibility == Visibility.Visible
                ? Visibility.Visible : Visibility.Collapsed;
        var any = false;
        foreach (FrameworkElement e in _glance.Children)
        {
            if (e.Visibility != Visibility.Visible) continue;
            e.Margin = new Thickness(any ? 14 : 0, 0, 0, 0);
            any = true;
        }
        _glanceChanged(any);
    }

    public void Dispose()
    {
        foreach (var (_, view, _) in _segments) Visible.RemoveValueChanged(view, OnVisible);
        _segments.Clear();
        _pill.Children.Clear();
        _glance.Children.Clear();
    }
}
