using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using QNotch.Modules;
using QNotch.Modules.FileTray;
using QNotch.Modules.Taildrop;
using QNotch.Shell;

/// <summary>Drop screen targets (spec/drop-screen.md): what File tray and Taildrop offer for the dragged files, and when a tile is off.</summary>
static class DropChecks
{
    public static void Run()
    {
        // File tray: one target, off only when every dragged item is already in the tray.
        var tray = new FileTrayState();
        tray.Items.Add(new TrayItem(@"C:\Docs\a.txt"));
        string[]? added = null;
        var t = FileTrayModule.DropTarget(tray, [@"c:\docs\A.TXT"], p => added = p);
        Require(t.Id == "add" && !t.Enabled && t.Subtitle == "Already in the tray");
        t = FileTrayModule.DropTarget(tray, [@"C:\Docs\a.txt", @"C:\Docs\b.txt"], p => added = p);
        Require(t.Enabled && t.Subtitle == "Keep them within reach");
        t.Drop([@"C:\Docs\b.txt"]);
        Require(added is [@"C:\Docs\b.txt"]);
        Require(FileTrayModule.DropTarget(tray, [], _ => { }).Enabled);

        // Taildrop: one tile per device while Tailscale is ready; the reason a tile is off is its subtitle.
        var st = new TaildropState();
        (TaildropDevice Device, string[] Paths)? sent = null;
        IReadOnlyList<DropTarget> Targets(IReadOnlyList<string> files, bool folders = false) =>
            TaildropModule.DropTargets(st, files, _ => folders, (d, p) => sent = (d, p));

        Require(Targets(["a"]) is [{ Enabled: false, Title: "Checking Tailscale" }]);
        st.Set(TaildropAvailability.NotRunning, null, null, "");
        Require(Targets(["a"]) is [{ Id: "unavailable", Enabled: false, Title: "Tailscale is not running" }]);
        st.Set(TaildropAvailability.Ready, [], [], "");
        Require(Targets(["a"]) is [{ Enabled: false, Title: "No devices can receive files" }]);

        st.Set(TaildropAvailability.Ready, [new("n1", "alpha", "windows", true), new("n2", "beta", "linux", false)], [], "");
        var list = Targets(["a.txt"]);
        Require(list.Count == 2 && list[0] is { Id: "n1", Enabled: true, Subtitle: "Windows" } && list[1] is { Id: "n2", Enabled: false, Subtitle: "Offline" });
        list[0].Drop(["a.txt"]);
        Require(sent is { Device.Id: "n1", Paths: ["a.txt"] });
        Require(Targets(["dir"], folders: true).All(x => !x.Enabled) && Targets(["dir"], folders: true)[0].Subtitle == "Folders can't be sent");
        st.SetTransfer(true, "n1", "Sending a.txt", "TextSecondaryBrush", 0.2);
        Require(Targets(["a.txt"]).All(x => !x.Enabled && x.Subtitle == "Busy sending"));
        Require(Targets(["dir"], folders: true).All(x => x.Subtitle == "Folders can't be sent")); // the folder reason wins over busy
    }

    /// <summary>More targets than fit: a drag that rests at an edge reaches the last one and comes back, without a wheel or a moving pointer.
    /// Runs on the STA thread of an app with the theme loaded.</summary>
    public static void Scrolling()
    {
        var sources = new Registry<DropSourceDescriptor>();
        for (var s = 0; s < 4; s++)
        {
            var n = s;
            sources.Register(new($"s{n}", $"Source {n}", "", n, _ => [.. Enumerable.Range(0, 5).Select(i => new DropTarget($"t{i}", $"Target {i}", "", _ => { }))]));
        }
        var screen = new DropScreen(sources);
        void Layout() { screen.Measure(new Size(720, 380)); screen.Arrange(new Rect(0, 0, 720, 380)); screen.UpdateLayout(); }
        void Wait(int ms)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
        bool Until(Func<bool> done) { for (var i = 0; i < 300 && !done(); i++) Wait(15); return done(); }
        void Drag(RoutedEvent what, UIElement over, double y)
        {
            var args = (DragEventArgs)typeof(DragEventArgs).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single()
                .Invoke([new DataObject(DataFormats.FileDrop, new[] { @"C:\Docs\a.txt" }), DragDropKeyStates.LeftMouseButton, DragDropEffects.Copy, screen, new Point(100, y)]);
            args.RoutedEvent = what;
            over.RaiseEvent(args);
        }
        screen.Show([@"C:\Docs\a.txt"]);
        Layout();
        var scroll = screen.Children.OfType<ScrollViewer>().Single();
        var bar = (UIElement)scroll.Template.FindName("PART_VerticalScrollBar", scroll);
        Require(scroll.ScrollableHeight > 200 && bar.Opacity == 1 && bar.Visibility == Visibility.Visible);
        double Top(FrameworkElement e) => e.TranslatePoint(new Point(), scroll).Y;
        var tiles = Tiles(screen).ToList();
        Require(tiles.Count == 20 && Top(tiles[^1]) > scroll.ActualHeight);

        // In the middle nothing moves. The event goes to a tile: the tile handles DragOver, the screen must still see it.
        Drag(DragDrop.PreviewDragOverEvent, tiles[0], 200);
        Wait(150);
        Require(scroll.VerticalOffset == 0);

        // One event at the bottom edge, then a still pointer.
        Drag(DragDrop.PreviewDragOverEvent, tiles[0], 379);
        Require(Until(() => scroll.VerticalOffset > 0) && scroll.VerticalOffset < scroll.ScrollableHeight);
        Require(Until(() => scroll.VerticalOffset == scroll.ScrollableHeight) && Top(tiles[^1]) + tiles[^1].ActualHeight <= scroll.ActualHeight);

        // Leaving stops it, over the header it scrolls back, and the next drag starts at the top.
        Drag(DragDrop.PreviewDragOverEvent, screen, 20);
        Require(Until(() => scroll.VerticalOffset < scroll.ScrollableHeight));
        Drag(DragDrop.PreviewDragLeaveEvent, screen, 20);
        Wait(50);
        var left = scroll.VerticalOffset;
        Require(left > 0 && left < scroll.ScrollableHeight);
        Wait(150);
        Require(scroll.VerticalOffset == left);
        Drag(DragDrop.PreviewDragOverEvent, screen, 20);
        screen.Hide();
        Wait(150);
        screen.Show([@"C:\Docs\a.txt"]);
        Layout();
        Require(scroll.VerticalOffset == 0);
        screen.Hide();

        Require(DropScreen.SpeedAt(150, 300) == 0 && DropScreen.SpeedAt(40, 300) == 0 && DropScreen.SpeedAt(260, 300) == 0);
        Require(DropScreen.SpeedAt(20, 300) == -300 && DropScreen.SpeedAt(280, 300) == 300 && DropScreen.SpeedAt(900, 300) == 600 && DropScreen.SpeedAt(-50, 300) == -600);
        Require(DropScreen.SpeedAt(10, 0) == 0);
    }

    static IEnumerable<Button> Tiles(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Button b) yield return b;
            else foreach (var t in Tiles(child)) yield return t;
        }
    }

    static void Require(bool condition) { if (!condition) throw new InvalidOperationException("assertion failed"); }
}
