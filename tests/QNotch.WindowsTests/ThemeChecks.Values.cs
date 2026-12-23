using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QNotch.Core;
using QNotch.Modules;
using QNotch.Modules.Media;
using QNotch.Shell;
using MediaTimeline = QNotch.Modules.Media.MediaTimeline;

internal static partial class ThemeChecks
{
    // Exercise the real event path without querying the user's media sessions or touching transport controls.
    static void PicturePlayer(PictureStage stage)
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        var ctx = new ModuleContext
        {
            Bus = new EventBus(dispatcher), Dispatcher = dispatcher, Settings = new SettingsStore { ReadOnly = true }, Cards = new(), Tabs = new(),
            SettingsSections = new(), Segments = new(), Search = new(), Shell = stage.Shell, Hotkeys = null!, Shortcuts = null!, Sounds = null!,
        };
        new MediaModule().Initialize(ctx);
        var states = new PillStates(ctx.States, new WindowsPresentationSettings(), dispatcher);
        var theme = ThemeCollection.Load(Fixture(Mixed), out _)!.Themes.Single(t => t.Name == "Shapes").Pictures!;
        var card = ctx.Cards.Find("media")!.Factory();
        var player = (MediaState)card.DataContext;
        states.Follow(true);
        ctx.Bus.Post(new MediaProps("Song", "", "", "Player", theme.Pictures["square"].Image));
        ctx.Bus.Post(new MediaPlayback(true, true, true, true, true, 1));
        ctx.Bus.Post(new MediaTimeline(TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(3), DateTimeOffset.Now));
        var host = (System.Windows.Controls.Grid)stage.Window.RootElement;
        card.Width = 450;
        card.Height = 140;
        host.Children.Add(card);
        Settle();
        var tile = Descendants(card).OfType<ArtworkTile>().Single();
        bool[] Hits() => [.. new[] { 1, 4, 10, 37, 70 }.Select(n => tile.InputHitTest(new Point(n, n)) is not null)];
        var original = Hits();
        var record = Player(states, theme, () => Environment.TickCount64);
        record.Running = true;
        Settle();
        var artwork = Descendants(tile).OfType<System.Windows.Controls.Image>().Single();
        Require(player.ThemedArtwork is DrawingImage && artwork.Source == player.ThemedArtwork && record.Image == player.ThemedArtwork && record.Waiting,
            "a playing media session did not reach the card's record");
        Require(original[3] && original.SequenceEqual(Hits()), "themed artwork changed the ordinary tile's hit target");
        ctx.Bus.Post(new MediaPlayback(false, true, true, true, true, 1));
        Settle();
        Require(player.ThemedArtwork is not null && !record.Waiting, "a pause lost the artwork or kept the deadline");
        PlayerPosition(ctx.Bus, player);
        ctx.Bus.Post(new MediaSessions([], null));
        Settle();
        Require(player.ThemedArtwork is null && player.Artwork is null && !record.Waiting, "a closed session kept its cover");
        record.Dispose();
        states.Follow(false);
        host.Children.Remove(card);
    }

    // Players report a position only when something changes, so between two reports the module counts on from the last one.
    static void PlayerPosition(EventBus bus, MediaState player)
    {
        double At() => player.Progress * player.Duration.TotalSeconds;
        bus.Post(new MediaPlayback(true, true, true, true, true, 1));
        bus.Post(new MediaTimeline(TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(3), DateTimeOffset.Now.AddMinutes(-1)));
        Settle();
        Require(At() is >= 70 and < 80, $"a report from a minute ago shows {At():0} s");
        player.PlayPauseCommand.Execute(null);
        Require(!player.IsPlaying && At() is >= 70 and < 80, $"Pause moved the song to {At():0} s");
        player.LastTimelineUpdate -= TimeSpan.FromSeconds(90); // a pause of a minute and a half
        player.PlayPauseCommand.Execute(null);
        Require(player.IsPlaying && At() is >= 70 and < 80, $"Play counted the pause and moved the song to {At():0} s");
        player.LastTimelineUpdate -= TimeSpan.FromSeconds(20);
        bus.Post(new MediaPlayback(false, true, true, true, true, 1));
        Settle();
        Require(!player.IsPlaying && At() is >= 90 and < 100, $"a pause in the player moved the song to {At():0} s");
    }

    /// <summary>The record of a theme, as Now playing shows it.</summary>
    static RecordPlayer Player(PillStates states, PictureTheme theme, Func<long> now) => theme.Record is { } r
        ? new(states, r.Plan, r.Width, r.Height, theme.Pictures[r.Picture].Image, theme.Pictures[r.Plan.Arm].Image, now, inNowPlaying: true) : throw new InvalidOperationException("no record");

    /// <summary>A pet of the hours, a pet that plays the song, and the record in Now playing.</summary>
    static void PictureValues()
    {
        var pack = ThemeCollection.Load(Fixture(Mixed), out _)!;
        var theme = pack.Themes.Single(t => t.Name == "Shapes").Pictures!;
        var (dial, day) = (pack.Pets.Single(p => p.Name == "Dial"), pack.Pets.Single(p => p.Name == "Hours"));
        var sources = new Registry<PillState>();
        var playback = new PillValue<PillPlayback>("playing", "player", "");
        var timer = new PillState("timer-ended", "timer", "");
        sources.Register(playback);
        sources.Register(timer);
        var presentation = new WindowsPresentationSettings();
        var states = new PillStates(sources, presentation, Dispatcher.CurrentDispatcher);
        var now = 100L;
        var hour = 11;
        var clock = new PetState(states) { LocalTime = () => new DateTime(2026, 1, 1, hour, 0, 0) };
        states.Follow(true);
        clock.LayerVisibilityChanged(true);
        clock.Wear(day);
        Require(clock.WaitingForHour && clock.Picture() == day.Pictures["square"].Image, "the current hour's picture is missing");
        var paints = 0;
        clock.Repainted += _ => paints++;
        hour = 12;
        clock.RefreshHour();
        Require(paints == 1 && clock.Picture() == day.Pictures["dot"].Image, "the picture did not change at noon");
        hour = 23;
        clock.RefreshHour();
        Require(paints == 1, "an unchanged picture was painted on the hour");
        hour = 0;
        clock.RefreshHour();
        Require(paints == 2 && clock.Picture() == day.Pictures["square"].Image, "the picture did not change at midnight");
        clock.LayerVisibilityChanged(false);
        Require(!clock.WaitingForHour, "no visible display, but the hour is waited for");
        clock.LayerVisibilityChanged(true);
        Require(clock.WaitingForHour, "a newly visible display does not wait for the hour");
        clock.Wear(null);
        Require(!clock.WaitingForHour, "without the pet the hour is waited for");

        static RotateTransform Arm(ImageSource image) => (RotateTransform)((DrawingGroup)((DrawingGroup)((DrawingImage)image).Drawing).Children[2]).Transform;
        var pet = new PetState(states) { Now = () => now };
        pet.LayerVisibilityChanged(true);
        pet.Wear(dial);
        var turn = Arm(pet.Picture()!);
        double Angle() => turn.Angle;
        Require(Angle() == -180 && !pet.Player!.Waiting, "a missing session moved the indicator");
        PictureDownsample(pet, (ImageDrawing)((DrawingGroup)((DrawingImage)pet.Picture()!).Drawing).Children[0]);
        var record = Player(states, theme, () => now);
        record.Running = true;
        var image = record.Image;
        var cover = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 0, 0, 255, 255 }, 4);
        cover.Freeze();
        ImageSource? shown = null;
        var track = new PillPlayback(cover, true, 0.5, 0.01, now, v => shown = v);
        playback.SetValue(track);
        Require(image == shown && pet.Picture(panel: false) == pet.Picture() && pet.Picture() != image && Angle() == 90 && Arm(image).Angle == 90 && pet.Player!.Waiting && record.Waiting, "the pet and the record are not both half-way, or share one image");
        now += 50000;
        pet.Player!.Refresh();
        Require(Angle() == 180 && !pet.Player!.Waiting, "the indicator did not stop at the end");
        playback.SetValue(track with { At = now, Fraction = 0.25 });
        Require(Angle() == 45 && pet.Player!.Waiting, "a seek did not reset the deadline");
        timer.Set(true, "Time is up");
        Require(Angle() == -180 && !pet.Player!.Waiting, "the indicator moved while the timer was up");
        timer.Set(false, "");
        Require(Angle() == 45 && pet.Player!.Waiting, "the indicator stayed parked after the timer was cleared");
        playback.SetValue(track with { Playing = false, PerSecond = 0 });
        Require(Angle() == -180 && !pet.Player!.Waiting, "the paused indicator moved");
        // The arm is parked outside this fixture's bounds. The center must be covered, the corner untouched.
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawImage(image, new Rect(0, 0, 48, 48));
        var render = new RenderTargetBitmap(48, 48, 96, 96, PixelFormats.Pbgra32);
        render.Render(visual);
        var pixels = new uint[48 * 48];
        render.CopyPixels(pixels, 48 * 4, 0);
        Require(pixels[24 * 48 + 24] == 0xffff0000 && pixels[49] != 0xffff0000, "the artwork was not clipped to a circle");
        playback.SetValue(track with { Fraction = 0, PerSecond = 0 });
        Require(Angle() == 0 && !pet.Player!.Waiting, "unknown duration did not stay at the start");
        presentation.SetSegments(["player"], false);
        states.Refresh();
        Require(shown is null && Angle() == -180 && !pet.Player!.Waiting, "a hidden segment still shows artwork");
        playback.SetValue(track with { At = now });
        Require(shown is null && !pet.Player!.Waiting, "a hidden segment restarted a deadline");
        presentation.SetSegments(["player"], true);
        states.Refresh();
        Require(shown == image && pet.Player!.Waiting, "a newly visible segment skipped its current value");
        pet.LayerVisibilityChanged(true);
        pet.LayerVisibilityChanged(false);
        Require(pet.Player!.Waiting, "hiding one of two pills stopped the other");
        pet.LayerVisibilityChanged(false);
        record.Running = false;
        Require(!playback.Watched && !pet.Player!.Waiting && !record.Waiting && shown == image && Angle() == 90, "nothing shows, but something still listens or waits, or the last look is gone");
        Motion.Refresh(userReduce: false);
        pet.LayerVisibilityChanged(true);
        record.Running = true;
        Require(playback.Watched && pet.Player!.Waiting && record.Waiting, "a newly visible display missed the song");
        Require(Angle() == 90 && !turn.HasAnimatedProperties, "a newly visible part played a stale seek");
        void Until(Func<bool> done)
        {
            var until = Environment.TickCount64 + 3000;
            while (!done())
            {
                Require(Environment.TickCount64 < until, $"the rotating part stalled at {Angle()}");
                Settle();
                Thread.Sleep(1);
            }
        }
        now += 10000;
        pet.Player!.Refresh();
        Require(turn.HasAnimatedProperties && Angle() == 90, $"progress jumped instead of easing from the displayed angle ({turn.HasAnimatedProperties}, {Angle()})");
        Until(() => Angle() > 90);
        var during = Angle();
        Require(during < 108 && (turn.Transform(new Point(0, 12)) - new Point(0, 12)).Length < 1e-8, "rotation skipped its intermediate pose or moved the pivot");
        playback.SetValue(track with { At = now, Fraction = 0.25 });
        Require(Angle() == during, "a seek interrupted the arm with a jump");
        Until(() => !turn.HasAnimatedProperties);
        Require(Angle() == 45 && shown == image, "the image did not settle on the new position");
        playback.SetValue(track with { Playing = false, PerSecond = 0 });
        Require(Angle() == 45 && turn.HasAnimatedProperties, "pause jumped straight to the parked angle");
        Motion.Refresh(userReduce: true);
        Require(Angle() == -180 && !turn.HasAnimatedProperties, "enabling reduced motion kept the arm moving");
        Motion.Refresh(userReduce: false);
        playback.SetValue(track with { At = now });
        Require(turn.HasAnimatedProperties, "resuming playback did not ease from park");
        pet.Wear(null);
        record.Dispose();
        Motion.Refresh(userReduce: true);
        states.Follow(false);
        playback.SetValue(track);
        Require(shown is null && !playback.Watched && !turn.HasAnimatedProperties && pet.Player is null && !record.Waiting, "switching away kept timers, motion or artwork");
    }

    // A one-pixel highlight every four pixels should average to quarter white when drawn at 1x and 2x.
    // Sample the real pet visual. RenderOptions on its own can report HighQuality while the pixels are aliased.
    static void PictureDownsample(PetState pet, ImageDrawing plate)
    {
        var original = plate.ImageSource;
        var pixels = new uint[96 * 96];
        for (var i = 0; i < pixels.Length; i++) pixels[i] = i % 4 == 0 ? 0xffffffff : 0xff000000;
        plate.ImageSource = BitmapSource.Create(96, 96, 96, 96, PixelFormats.Bgra32, null, pixels, 96 * 4);
        var layer = new PetLayer(pet, () => { });
        layer.Measure(new Size(22, 12));
        layer.Arrange(new Rect(0, 0, 22, 12));
        layer.Place(new Rect(0, 0, 22, 12), 0, 1, false); // its box begins at 8
        foreach (var scale in new[] { 1, 2 })
        {
            var image = new RenderTargetBitmap(22 * scale, 12 * scale, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            image.Render(layer);
            var sample = Pixel(image, 14 * scale, 6 * scale);
            // WPF's filter depends on the scale. Both must stay well away from bilinear's black or half-white.
            Require(sample is { A: 255, R: >= 32 and <= 96 }, $"high-contrast detail aliased at {scale}x: {sample}");
        }
        layer.Detach();
        plate.ImageSource = original;
    }
}
