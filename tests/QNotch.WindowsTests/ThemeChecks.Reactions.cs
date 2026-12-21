using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using QNotch.Core;
using QNotch.Modules;
using QNotch.Modules.Volume;
using QNotch.Shell;
using QNotch.Theme;

/// <summary>What a picture theme's part does with the pointer, the events it plays and what it follows (spec/picture-themes.md, Checks: Pointer, Events, Following, Idle).</summary>
internal static partial class ThemeChecks
{
    static Dictionary<string, string> Named(params (string Key, string Picture)[] pairs) => pairs.ToDictionary(p => p.Key, p => p.Picture);
    static Dictionary<string, IReadOnlyList<MoveStep>> Sequences(params (string Key, string Picture, int Ms)[] moves) =>
        moves.ToDictionary(m => m.Key, m => (IReadOnlyList<MoveStep>)[new MoveStep(m.Picture, m.Ms)]);

    /// <summary>Volume moves its slider for the wheel anywhere on its card, also away from the slider: that counts as the user moving it
    /// (spec/picture-themes.md, Following). With read-only settings the module never opens the audio device.</summary>
    static void VolumeWheel()
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        var ctx = new ModuleContext
        {
            Bus = new EventBus(dispatcher), Dispatcher = dispatcher, Settings = new SettingsStore { ReadOnly = true }, Cards = new(), Tabs = new(),
            SettingsSections = new(), Segments = new(), Search = new(), Shell = null!, Hotkeys = null!, Shortcuts = null!, Sounds = null!,
        };
        new VolumeModule().Initialize(ctx);
        var card = ctx.Cards.Find("volume")!.Factory();
        card.Measure(new Size(300, 120));
        card.Arrange(new Rect(0, 0, 300, 120));
        var slider = Descendants(card).OfType<Slider>().Single();
        UIElement? moved = null;
        card.AddHandler(Grip.MovedEvent, new RoutedEventHandler((_, e) => moved = e.OriginalSource as UIElement));
        var before = slider.Value;
        card.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, 120) { RoutedEvent = UIElement.MouseWheelEvent });
        Require(slider.Value == before + 2 && moved is not null && moved == Grip.Of(slider), $"the wheel on the Volume card moves its slider from {before} to {slider.Value} and says so from {moved}");
    }

    static void PictureReactions(PictureStage stage)
    {
        VolumeWheel();
        var (w, shell, parts) = (stage.Window, stage.Shell, stage.Shell.Parts);
        var pictures = stage.Theme.Pictures!.Pictures;
        string Name(bool panel = true) => pictures.First(p => p.Value.Image == parts.Picture(0, panel)).Key;
        void Wait(Func<bool> done, string what) { var until = Environment.TickCount64 + 5000; while (!done()) { Require(Environment.TickCount64 < until, what); Settle(); Thread.Sleep(2); } }
        void Open() { shell.SelectTab("home"); shell.OpenPanel(); Wait(() => stage.Parts.InPanel(0), "the panel is not open, or the part is not in it"); }
        void Close() { shell.ClosePanel(); Wait(() => !stage.Parts.Opened, "the panel does not close"); }
        Point Middle() { var r = stage.Parts.At(0).Place; return new(r.X + r.Width / 2, r.Y + r.Height / 2); }
        var far = new Point(5, 5);
        for (var i = 3; i < 9; i++) stage.Cards.SetVisible("row" + i, true); // the panel's checks hid them: Home scrolls again

        // Only a part with a use for the pointer takes it, and only on the visible pixels of its pictures: this one is clear in its top 8.
        stage.WearPart(p => p with { Pictures = Named(("rest", "block")), Moves = Sequences(("click", "block", 30)), Pointer = Named(), Follow = Named() });
        Open();
        var at = stage.Parts.At(0).Place;
        bool Takes(double x, double y) => w.RootElement.InputHitTest(new Point(at.X + x, at.Y + y)) == stage.Parts;
        Require(Takes(22, 30) && !Takes(22, 4), "a part in the panel does not take the pointer on its visible pixels only");
        Close();
        stage.WearPart(p => p with { Pictures = Named(("rest", "block")), Moves = Sequences(("song", "block", 30)), Pointer = Named(("left", "block-up"), ("right", "card")), Follow = Named() });
        Open();
        at = stage.Parts.At(0).Place;
        Require(!Takes(22, 30), "a part with no use for the pointer takes it in the panel");

        // Its direction from the part: the side the pointer is on, in the panel only, and the state's picture once the pointer is off the panel.
        stage.Parts.Track(Middle() + new Vector(-100, 40));
        Require(Name() == "block-up" && Name(panel: false) == "block", $"the pointer at the left shows {Name()}, on another display {Name(panel: false)}");
        stage.Parts.Track(Middle() + new Vector(100, -40));
        Require(Name() == "card", "the pointer at the right shows " + Name());
        stage.Parts.Track(null);
        Require(Name() == "block", "off the panel the part shows " + Name());
        stage.Parts.Track(Middle() + new Vector(-100, 0));
        Close();
        Require(Name() == "block", "closed, the part keeps the pointer's picture");
        string? Way(Vector v, params string[] keys) => ThemeParts.Direction(keys.ToDictionary(k => k, k => k), v);
        string[] four = ["left", "right", "above", "below"], eight = [.. PictureTheme.PointerKeys.Skip(2)];
        Require(Way(new(0, -10), "left", "right") == "left" && Way(new(1, -10), "left", "right") == "right" && Way(new(-1, -10), "left", "right") == "left", "left or right straight above");
        Require(Way(new(10, -10), four) == "right" && Way(new(-10, 10), four) == "left" && Way(new(1, -10), four) == "above" && Way(new(2, 10), four) == "below", "a tie does not go to the one closer to horizontal");
        Require(Way(new(10, -10), eight) == "above-right" && Way(new(-10, 1), eight) == "left" && Way(new(3, 10), eight) == "below" && Way(new(10, 3), eight) == "right" && Way(new(-10, 10), eight) == "below-left",
            "eight directions do not each cover 45 degrees");
        Require(Way(new(5, 5), "over", "pressed") is null, "the part has a direction without one");

        // On the part: over, pressed, and the clicks in a row with their fallback to fewer clicks. A click does nothing else.
        Motion.Refresh(userReduce: false);
        stage.WearPart(p => p with { Pictures = Named(("rest", "block")), Moves = Sequences(), Pointer = Named(("over", "block-up"), ("pressed", "card")), Follow = Named() });
        Open();
        stage.Parts.Track(Middle());
        Require(Name() == "block-up", "the pointer on the part shows " + Name());
        Require(stage.Parts.Press(Middle()) && Name() == "card", "pressed, the part shows " + Name());
        Require(stage.Parts.Release(Middle()) && Name() == "block-up", "let go, the part shows " + Name());
        stage.Parts.Track(far);
        Require(Name() == "block", "the pointer off the part leaves " + Name());
        Close();
        long now = 0;
        parts.Now = () => now;
        var started = 0;
        void Count(int part, bool settled) { if (!settled) started++; }
        parts.Repainted += Count;
        stage.WearPart(p => p with { Pictures = Named(("rest", "block")), Moves = Sequences(("click", "block-up", 1000), ("click-3", "card", 1000)), Pointer = Named(), Follow = Named() });
        Open();
        string Click(long time)
        {
            now = time;
            Require(stage.Parts.Press(Middle()) && stage.Parts.Release(Middle()), "a click on the part is not taken");
            Settle();
            return Name();
        }
        started = 0;
        var row = new[] { Click(0), Click(400), Click(800), Click(1200), Click(1600), Click(2000), Click(2600) };
        Require(row.SequenceEqual(["block-up", "block-up", "card", "card", "card", "card", "block-up"]) && started == 7, $"clicks in a row play {string.Join(", ", row)}, {started} sequences");
        Require(shell.Mode == ShellMode.Expanded, "a click on a part in the panel closes it");
        Require(!stage.Parts.Press(far) && !stage.Parts.Release(far), "a click beside the part is taken");
        Close();
        Wait(() => !parts.IsMoving, "a click's sequence does not end");

        // The pointer's events: pointer-move waits while a sequence plays, and nothing comes while the part is on the pill.
        stage.WearPart(p => p with { Pictures = Named(("rest", "block")), Moves = Sequences(("pointer-in", "card", 300), ("pointer-move", "block-up", 30), ("pointer-out", "card", 30)), Pointer = Named(), Follow = Named() });
        stage.Parts.Track(Middle());
        Settle();
        Require(!parts.IsMoving, "the pointer on a part on the pill plays a sequence");
        Open();
        started = 0;
        stage.Parts.Track(far);
        stage.Parts.Track(Middle());
        Require(started == 1 && Name() == "card", "the pointer coming onto the part plays " + Name());
        stage.Parts.Track(Middle() + new Vector(1, 0));
        Require(started == 1 && Name() == "card", "pointer-move ends the sequence that plays");
        Wait(() => !parts.IsMoving, "pointer-in does not end");
        stage.Parts.Track(Middle() + new Vector(2, 0));
        Require(started == 2 && Name() == "block-up", "pointer-move plays " + Name());
        stage.Parts.Track(far);
        Require(started == 3 && Name() == "card", "the pointer leaving the part plays " + Name());
        Close();
        Wait(() => !parts.IsMoving, "pointer-out does not end");
        parts.Repainted -= Count;
        parts.Now = () => Environment.TickCount64;

        // Events: each plays its sequence; the moments the theme wants are its own; reduced motion plays nothing.
        var moments = PictureTheme.Events.Where(e => !PictureTheme.IsPointerEvent(e) && e is not ("song" or "panel-opened" or "panel-closed" or "edit-started" or "edit-ended")).ToArray();
        stage.WearPart(p => p with { Moves = PictureTheme.Events.Where(e => !PictureTheme.IsPointerEvent(e)).ToDictionary(e => e, e => (IReadOnlyList<MoveStep>)[new MoveStep("card", 30)]), Pointer = Named(), Follow = Named() });
        Require(moments.All(parts.Moments.Wants) && !parts.Moments.Wants("click"), "the moments wanted are not the theme's");
        foreach (var e in moments)
        {
            parts.Moments.Raise(e);
            Require(parts.IsMoving && Name() == "card", e + " plays nothing");
            Wait(() => !parts.IsMoving, e + " does not end");
        }
        void Plays(Action act, string e) { act(); Require(parts.IsMoving && Name(panel: false) == "card", e + " plays nothing"); Wait(() => !parts.IsMoving, e + " does not end"); }
        Plays(() => shell.OpenPanel(), "panel-opened");
        Plays(() => shell.IsEditMode = true, "edit-started");
        Plays(() => shell.IsEditMode = false, "edit-ended");
        Plays(shell.ClosePanel, "panel-closed");
        Settle();
        Motion.Refresh(userReduce: true);
        parts.Moments.Raise("muted");
        Require(!parts.IsMoving, "with reduced motion an event plays a sequence");
        stage.Wear(stage.Theme);
        Require(!parts.Moments.Wants("muted"), "a theme without the sequence still wants the moment");

        // A slider: followed while the user moves it and not while it moves by itself, back 800 later, and not with reduced motion.
        Motion.Refresh(userReduce: false);
        stage.WearPart(p => p with { Follow = Named(("slider", "block-up"), ("card", "card")) });
        Open();
        var spot = stage.Parts.At(0).Place;
        var slider = Descendants(w.TabHost).OfType<Slider>().Single();
        var thumb = Grip.Of(slider)!;
        slider.Value = 70;
        Settle();
        Settle();
        Require(!shell.Follower.Following && stage.Parts.At(0).Place == spot, "a slider that moves by itself is followed");
        void OnGrip(string when)
        {
            var grip = thumb.TransformToAncestor(w.RootElement).TransformBounds(new Rect(thumb.RenderSize));
            var on = stage.Parts.At(0).Place;
            Require(shell.Follower.Following && Math.Abs(on.X + on.Width / 2 - (grip.X + grip.Width / 2)) < 1 && Math.Abs(on.Y - (grip.Y + grip.Height / 2 - 34)) < 1 && Name() == "block-up",
                $"{when}: the part is at {on}, the grip at {grip}, with {Name()}");
        }
        Grip.Moved(thumb);
        Settle();
        Require(stage.Parts.Gliding, "the part jumps onto the slider");
        Wait(() => !stage.Parts.Gliding, "the part does not arrive on the slider");
        OnGrip("there");
        slider.Value = 20;
        Settle();
        Grip.Moved(thumb);
        Settle();
        var moved = Environment.TickCount64;
        OnGrip("with the grip");
        Wait(() => !shell.Follower.Following && !stage.Parts.Gliding, "the part does not go back from the slider");
        Require(Environment.TickCount64 - moved >= 750 && stage.Parts.At(0).Place == spot && Name() == "block", $"back from the slider after {Environment.TickCount64 - moved} ms, the part is at {stage.Parts.At(0).Place}, not {spot}");
        // Without a place of its own (here Home is scrolled) it appears on the grip at once and is gone again after.
        var scrolled = Descendants(w.TabHost).OfType<HomeView>().Single();
        scrolled.ScrollToVerticalOffset(40);
        Settle();
        Settle();
        Require(stage.Parts.At(0).Opacity == 0, "the part shows while Home is scrolled");
        Grip.Moved(thumb);
        Settle();
        Require(!stage.Parts.Gliding && stage.Parts.At(0).Opacity == 1, "a part without a place does not appear on the slider at once");
        OnGrip("without a place");
        Wait(() => !shell.Follower.Following, "a part without a place does not leave the slider");
        Settle();
        Require(stage.Parts.At(0).Opacity == 0 && !stage.Parts.Gliding, "a part without a place stays after the slider, or goes somewhere");
        scrolled.ScrollToVerticalOffset(0);
        Settle();
        Settle();
        Require(stage.Parts.At(0).Place == spot && stage.Parts.At(0).Opacity == 1, "the part does not come back to its place after the slider");
        Motion.Refresh(userReduce: true);
        Grip.Moved(thumb);
        Settle();
        Settle();
        Require(!shell.Follower.Following && stage.Parts.At(0).Place == spot, "with reduced motion a slider is followed");

        // A card in edit mode: the part stays on its card and moves with it, jumps onto the card that is dragged and stays there, hides with
        // the card's edge out of view, and goes back after.
        Motion.Refresh(userReduce: false);
        shell.IsEditMode = true;
        Settle();
        Settle();
        var still = stage.Parts.At(0);
        Require(still.Opacity == 1 && (still.Place.Location - spot.Location).Length < 3, $"in edit mode the part is at {still.Place}, not on its card at {spot}");
        CardHost Card(string id) => Descendants(w.TabHost).OfType<CardHost>().Single(c => c.Descriptor.Id == id);
        var shift = (TranslateTransform)((TransformGroup)Card("two").RenderTransform).Children[2];
        shift.X += 30;
        Settle();
        Require(stage.Parts.At(0).Place.X - still.Place.X is > 27 and < 33, $"the part is not moved with its card: {stage.Parts.At(0).Place.X - still.Place.X}");
        shift.X -= 30;
        var one = Card("one");
        shell.Follower.Lift(one);
        Settle();
        Point Edge() => one.TransformToAncestor(w.RootElement).Transform(new Point(one.ActualWidth / 2, 0));
        bool OnOne() { var p = stage.Parts.At(0).Place; return Math.Abs(p.X + p.Width / 2 - Edge().X) < 3 && Math.Abs(p.Y - (Edge().Y - 34)) < 3 && stage.Parts.At(0).Opacity == 1; }
        Require(OnOne() && Name() == "card", $"the part does not ride the dragged card: it is at {stage.Parts.At(0).Place}, the card's edge at {Edge()}, with {Name()}");
        shell.Follower.Drop();
        Settle();
        Require(OnOne() && Name() == "block", "after the drop the part leaves the card, or keeps the picture for following");
        var home = Descendants(w.TabHost).OfType<HomeView>().Single();
        home.ScrollToVerticalOffset(40);
        Settle();
        Settle();
        Require(stage.Parts.At(0).Opacity == 0, $"the part shows with its card's edge out of view: Home is scrolled {home.VerticalOffset}, the edge at {one.TransformToAncestor(home).Transform(new Point(one.ActualWidth / 2, 0))}");
        home.ScrollToVerticalOffset(0);
        Settle();
        Settle();
        Require(OnOne(), "the part does not come back with its card's edge");
        shell.IsEditMode = false;
        Settle();
        Wait(() => !stage.Parts.Gliding && !shell.Follower.Following, "the part does not go back after edit mode");
        Require(stage.Parts.At(0) == (spot, 1.0), $"after edit mode the part is at {stage.Parts.At(0)}, not {spot}");

        // Nothing is left running.
        Close();
        Wait(() => !parts.IsMoving && !stage.Parts.Gliding, "something still moves after the panel closed");
        Require(!shell.Follower.Following, "something still follows after the panel closed");
        Motion.Refresh(userReduce: true);
        stage.Wear(stage.Theme);
    }
}
