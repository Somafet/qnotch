using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using QNotch.Modules.Agents;
using QNotch.Modules.Capture;
using QNotch.Modules.Media;
using QNotch.Modules.Notifications;
using QNotch.Modules.Pomodoro;
using QNotch.Modules.Stats;
using QNotch.Modules.Weather;
using MediaState = QNotch.Modules.Media.MediaState;

/// <summary>Segment factories can run more than once and their views can be thrown away (spec/all-displays.md, Modules).</summary>
internal static class SegmentViewChecks
{
    /// <summary>Runs on the STA thread of an app with the theme loaded.</summary>
    public static void Run()
    {
        var stats = new StatsState { GpuAvailable = true, Clock = "12:34" };
        var agents = new AgentsState { PillText = "one", PillVisible = true };
        var notes = new NotificationsState { HasUnread = true, UnreadText = "1" };
        var media = new MediaState(new MediaModule()) { HasSession = true, IsNowPlaying = true, Title = "Title", Artist = "Artist" };
        var weather = new WeatherState { PillVisible = true, GameVisible = true, TempText = "1°" };
        var capture = new CaptureModule();
        var timer = new PomodoroModule();
        var gpu = 0;
        void Wanted(bool on) => gpu += on ? 1 : -1;
        Func<FrameworkElement>[] factories =
        [
            () => MediaSegments.Pill(media), () => MediaSegments.Glance(media), () => MediaSegments.Game(media),
            () => NotificationSegments.Unread(notes), () => NotificationSegments.Glance(notes),
            () => AgentsViews.Segment(agents),
            () => WeatherSegments.Pill(weather), () => WeatherSegments.Game(weather),
            () => StatsSegments.Pill(stats, Wanted), () => StatsSegments.GameGpu(stats, Wanted), () => StatsSegments.GameCpu(stats),
            capture.Segment, () => timer.Segment(gap: true),
        ];

        var kept = Show(factories);
        var gone = ShowAndThrowAway(factories, () => Require(gpu == 8, $"four hosts show two GPU views each, the module counted {gpu}"));
        Require(gpu == 2, $"one host is left, the module counted {gpu} GPU views");
        // WPF itself holds the last closed window for a few more dispatcher turns.
        for (var i = 0; i < 5; i++) { Settle(); GC.Collect(); GC.WaitForPendingFinalizers(); }
        var alive = gone.Count(v => v.IsAlive);
        Require(alive == 0, $"{alive} of {gone.Count} thrown away views are still alive");

        // The views that stay follow their state after the collections: they hold their own handlers.
        agents.PillText = "two";
        agents.NeedsYou = true;
        notes.Toast = new Note { Id = "n", App = "App", Title = "Toast" };
        Settle();
        var texts = Descendants(kept).OfType<TextBlock>().ToList();
        Require(texts.Any(t => t.Text == "two" && t.Foreground == kept.FindResource("WarningBrush")), "the agents view missed an update");
        Require(texts.Any(t => t.Text == "App: Toast" && t.IsVisible), "the toast view missed an update");
        kept.Close();
    }

    static Window Show(IEnumerable<Func<FrameworkElement>> factories)
    {
        var strip = new StackPanel();
        foreach (var f in factories) strip.Children.Add(f());
        var w = new Window { Content = strip, Left = -20000, Top = 0, Width = 400, Height = 600, ShowInTaskbar = false, ShowActivated = false };
        w.Show();
        Settle();
        return w;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static List<WeakReference> ShowAndThrowAway(Func<FrameworkElement>[] factories, Action whileShown)
    {
        var hosts = Enumerable.Range(0, 3).Select(_ => Show(factories)).ToList();
        whileShown();
        var views = hosts.SelectMany(Descendants).Select(v => new WeakReference(v)).ToList();
        Require(views.Count > 3 * factories.Length, "the hosts rendered nothing");
        foreach (var h in hosts) h.Close();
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
