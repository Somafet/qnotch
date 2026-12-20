using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using QNotch.Modules;
using QNotch.Modules.Agents;
using QNotch.Modules.Media;
using QNotch.Modules.Notifications;
using QNotch.Modules.Stats;
using QNotch.Modules.Weather;
using QNotch.Shell;
using MediaState = QNotch.Modules.Media.MediaState;

/// <summary>The pill on another display: thrown away without leaks, live while it shows, and reachable by assistive technology only then (spec/all-displays.md).</summary>
internal static class SatelliteChecks
{
    /// <summary>Runs on the STA thread of an app with the theme loaded.</summary>
    public static void Run()
    {
        var stats = new StatsState { GpuAvailable = true, Clock = "12:34" };
        var agents = new AgentsState { PillText = "one", PillVisible = true };
        var notes = new NotificationsState { HasUnread = true, UnreadText = "1" };
        var media = new MediaState(new MediaModule()) { HasSession = true, IsNowPlaying = true, Title = "Title", Artist = "Artist" };
        var weather = new WeatherState { PillVisible = true, TempText = "1°" };
        var gpu = 0;
        var segments = new Registry<SegmentDescriptor>();
        segments.Register(new("media.pill", SegmentSlot.PillLeft, 10, () => MediaSegments.Pill(media)));
        segments.Register(new("notifications.pill", SegmentSlot.PillRight, 5, () => NotificationSegments.Unread(notes)));
        segments.Register(new("agents.pill", SegmentSlot.PillRight, 6, () => AgentsViews.Segment(agents)));
        segments.Register(new("weather.pill", SegmentSlot.PillRight, 9, () => WeatherSegments.Pill(weather)));
        segments.Register(new("stats.pill", SegmentSlot.PillRight, 10, () => StatsSegments.Pill(stats, on => gpu += on ? 1 : -1)));
        segments.Register(new("media.glance", SegmentSlot.Glance, 10, () => MediaSegments.Glance(media)));
        segments.Register(new("notifications.glance", SegmentSlot.Glance, 20, () => NotificationSegments.Glance(notes)));

        var main = new NotchWindow { Offscreen = true };
        main.InitHandle();
        var kept = Open(main, segments);
        var gone = Several(main, segments, () => Require(gpu == 4, $"four pills show the GPU, the module counted {gpu}"));
        Require(gpu == 1, $"one pill is left, the module counted {gpu} GPU views");
        for (var i = 0; i < 5; i++) { Settle(); GC.Collect(); GC.WaitForPendingFinalizers(); }
        var alive = gone.Count(w => w.IsAlive);
        Require(alive == 0, $"{alive} of {gone.Count} thrown away views are still alive");

        // The view that stays follows its state after a collection: nothing but the view keeps its handlers.
        agents.PillText = "two";
        agents.NeedsYou = true;
        notes.Toast = new Note { Id = "n", App = "App", Title = "Toast" };
        Settle();
        var texts = Descendants(kept).OfType<TextBlock>().ToList();
        Require(texts.Any(t => t.Text == "two" && t.Foreground == kept.FindResource("WarningBrush")), "the agents view missed an update");
        Require(texts.Any(t => t.Text == "App: Toast" && t.IsVisible), "the toast view missed an update");
        Require(AutomationPeer(kept).GetAutomationId() == "pill-2" && AutomationPeer(kept).GetPattern(PatternInterface.Invoke) is IInvokeProvider, "the satellite cannot be pressed");
        Require(AutomationPeer(kept).GetName() == "QNotch", "the satellite has another name");

        // A peek takes the place of the segments and gives it back.
        kept.ShowPeek(new PeekContent("", "Peek", "AccentBrush"));
        Settle();
        Require(Descendants(kept).OfType<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text).Contains("Peek") && !texts.Any(t => t.Text == "two" && t.IsVisible), "the peek does not replace the segments");
        // A peek with a ring: the level's number, named for assistive technology, and no taller than the pill's line.
        kept.ShowPeek(new PeekContent("", "Peek", "TextPrimaryBrush", new PeekGauge(70, false, "Battery 70%")));
        Settle();
        var number = Descendants(kept).OfType<TextBlock>().SingleOrDefault(t => t.Text == "70" && t.IsVisible);
        var ringPeer = UIElementAutomationPeer.CreatePeerForElement(Descendants(kept).OfType<BatteryRing>().Single());
        Require(number is not null && ringPeer.GetName() == "Battery 70%" && ringPeer.GetAutomationControlType() == AutomationControlType.ProgressBar
            && ringPeer.GetPattern(PatternInterface.RangeValue) is IRangeValueProvider { Value: 70, IsReadOnly: true }, "the peek's ring has no number, or is not a named read-only progress bar");
        Require(Descendants(kept).OfType<BatteryRing>().Single().ActualHeight <= NotchWindow.PillH - 12, "the ring is taller than the pill's line");
        kept.ShowPeek(new PeekContent("", "Peek", "TextPrimaryBrush", new PeekGauge(100, true, "Battery 100%")));
        Settle();
        var full = Descendants(kept).OfType<TextBlock>().Single(t => t.Text == "100" && t.IsVisible);
        Require(full.ActualWidth <= BatteryRing.Diameter - 7, "\"100\" does not fit inside the ring");
        kept.ShowPeek(null);
        Settle();
        Require(!Descendants(kept).OfType<TextBlock>().Any(t => t.Text == "Peek" && t.IsVisible) && texts.Any(t => t.Text == "two" && t.IsVisible), "the peek stayed");

        var window = UIElementAutomationPeer.CreatePeerForElement(kept);
        Require(window.IsControlElement() && window.GetChildren() is { Count: > 0 }, "a satellite is not in the accessibility tree");
        kept.Park(true);
        Require(!window.IsControlElement() && window.GetChildren() is null, "a hidden satellite is in the accessibility tree");

        Require(NotchNudge.Land(20, 0, 400) == 0 && NotchNudge.Land(380, 0, 400) == 10000 && NotchNudge.Land(-200, -2000, 400) == -10000 && NotchNudge.Land(200, 0, 400) == 200, "a dropped pill lands elsewhere");
        kept.Close();
        main.Close();
    }

    static AutomationPeer AutomationPeer(Satellite s) => UIElementAutomationPeer.CreatePeerForElement(s.Surface);

    static Satellite Open(NotchWindow main, Registry<SegmentDescriptor> segments)
    {
        var s = new Satellite(main, Monitors.Get(0), segments, new(), new ThemeParts(new PillStates(new(), new(), main.Dispatcher))) { Number = 2 };
        s.Show();
        Settle();
        return s;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static List<WeakReference> Several(NotchWindow main, Registry<SegmentDescriptor> segments, Action whileOpen)
    {
        var open = Enumerable.Range(0, 3).Select(_ => Open(main, segments)).ToList();
        whileOpen();
        var views = open.SelectMany(s => Descendants(s).Append(s)).Select(v => new WeakReference(v)).ToList();
        Require(views.Count > 100, "the satellites rendered nothing");
        foreach (var s in open) s.Close();
        Settle();
        return views;
    }

    static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }

    static IEnumerable<FrameworkElement> Descendants(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is FrameworkElement element) yield return element;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }
}
