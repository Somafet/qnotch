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
    StateLine? _line;

    /// <summary>What shows next to the line: things that must not go unseen (spec/picture-themes.md, The pill).</summary>
    static readonly string[] BesideLine = ["capture.pill", "updates.pill"];

    /// <param name="glanceChanged">Whether any glance segment shows, now and after every change.</param>
    public SegmentStrips(Registry<SegmentDescriptor> segments, WindowsPresentationSettings presentation, Panel pill, Panel glance, Action<bool> glanceChanged)
    {
        (_pill, _glance, _presentation, _glanceChanged) = (pill, glance, presentation, glanceChanged);
        foreach (var slot in new[] { SegmentSlot.PillLeft, SegmentSlot.PillRight, SegmentSlot.Glance })
            foreach (var d in segments.Items)
                if (d.Slot == slot && SegmentHost.Build(d) is { } view) Add(d, view);
        Sync();
    }

    /// <summary>The space after a segment; none after the strip's last.</summary>
    Thickness Gap(SegmentDescriptor d, Border host) => new(0, 0, host == _pill.Children[^1] ? 0 : d.Slot == SegmentSlot.PillLeft ? 18 : 12, 0);

    void Add(SegmentDescriptor d, FrameworkElement view)
    {
        var host = new Border { Child = view, Tag = d.Id };
        if (d.Slot == SegmentSlot.Glance) _glance.Children.Add(host);
        else
        {
            view.Margin = new Thickness(0);
            _pill.Children.Add(host);
        }
        _segments.Add((d, view, host));
        // Hooked once per element: no polling. The descriptor keeps a hooked element alive until Dispose.
        Visible.AddValueChanged(view, OnVisible);
    }

    void OnVisible(object? sender, EventArgs e) => Sync();

    /// <summary>Shows one thing at a time in place of the segments, or the segments again (null).</summary>
    public void SetLine(PillStates? states)
    {
        if (states is null == _line is null) return;
        if (_line is not null)
        {
            _pill.Children.Remove(_line);
            _line.Dispose();
            _line = null;
        }
        else _pill.Children.Insert(0, _line = new StateLine(states!));
        Sync();
    }

    /// <summary>Whether a style's line leaves this segment in place. The song in the glance strip is in the line already.</summary>
    static bool StaysWithLine(SegmentDescriptor d) => d.Slot == SegmentSlot.Glance ? d.Id != "media.glance" : BesideLine.Contains(d.Id);

    /// <summary>Applies every segment's visibility, and the gaps between the visible ones next to a line and in the glance strip.</summary>
    public void Sync()
    {
        FrameworkElement? before = _line;
        foreach (var (d, view, host) in _segments)
        {
            host.Visibility = (d.Presented is not null || _presentation.SegmentVisible(d.Id)) && view.Visibility == Visibility.Visible && (_line is null || StaysWithLine(d))
                ? Visibility.Visible : Visibility.Collapsed;
            if (d.Slot == SegmentSlot.Glance) continue;
            host.Margin = _line is null ? Gap(d, host) : default;
            if (before is null || host.Visibility != Visibility.Visible) continue;
            before.Margin = new Thickness(0, 0, 12, 0); // next to the line only some show, so the last of them is not the strip's last
            before = host;
        }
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
        _line?.Dispose();
        _pill.Children.Clear();
        _glance.Children.Clear();
    }
}
