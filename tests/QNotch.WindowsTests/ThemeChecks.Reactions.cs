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

/// <summary>What the pet does with the pointer, the events it plays and what it follows (spec/pets.md, Checks: Pointer, Events, Following, Idle).</summary>
internal static partial class ThemeChecks
{
    static Dictionary<string, string> Named(params (string Key, string Picture)[] pairs) => pairs.ToDictionary(p => p.Key, p => p.Picture);
    static Dictionary<string, IReadOnlyList<MoveStep>> Sequences(params (string Key, string Picture, int Ms)[] moves) =>
        moves.ToDictionary(m => m.Key, m => (IReadOnlyList<MoveStep>)[new MoveStep(m.Picture, m.Ms)]);

    /// <summary>Volume moves its slider for the wheel anywhere on its card, also away from the slider: that counts as the user moving it
    /// (spec/pets.md, Following). With read-only settings the module never opens the audio device.</summary>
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

    static void PetReactions(PictureStage stage)
    {
        VolumeWheel();
        var (w, shell, pet) = (stage.Window, stage.Shell, stage.Shell.Pet);
        var pictures = stage.Pet.Pictures;
        string Name(bool panel = true) => pictures.First(p => p.Value.Image == pet.Picture(panel)).Key;
        void Wait(Func<bool> done, string what) { var until = Environment.TickCount64 + 5000; while (!done()) { Require(Environment.TickCount64 < until, what); Settle(); Thread.Sleep(2); } }
        void Open() { shell.SelectTab("home"); shell.OpenPanel(); Wait(() => stage.PetView.InPanel && !stage.PetView.Gliding, "the panel is not open, or the pet is not in it"); }
        void Close() { shell.ClosePanel(); Wait(() => !stage.PetView.Opened, "the panel does not close"); }
        Point Middle() { var r = stage.PetView.At.Place; return new(r.X + r.Width / 2, r.Y + r.Height / 2); }
        var far = new Point(5, 5);

        // Only a pet with a use for the pointer takes it, and only on the visible pixels of its pictures: this one is clear in its top 8.
        stage.WearPet(p => p with { States = Named(("rest", "block")), Moves = Sequences(("click", "block", 30)), Pointer = Named(), Follow = Named() });
        Open();
        var at = stage.PetView.At.Place;
        bool Takes(double x, double y) => w.RootElement.InputHitTest(new Point(at.X + x, at.Y + y)) == stage.PetView;
        Require(Takes(22, 30) && !Takes(22, 4), "a pet in the panel does not take the pointer on its visible pixels only");
        Close();
        stage.WearPet(p => p with { States = Named(("rest", "block")), Moves = Sequences(("song", "block", 30)), Pointer = Named(("left", "block-up"), ("right", "card")), Follow = Named() });
        Open();
        at = stage.PetView.At.Place;
        Require(!Takes(22, 30), "a pet with no use for the pointer takes it in the panel");

        // Its direction from the pet: the side the pointer is on, in the panel only, and the state's picture once the pointer is off the panel.
        stage.PetView.Track(Middle() + new Vector(-100, 40));
        Require(Name() == "block-up" && Name(panel: false) == "block", $"the pointer at the left shows {Name()}, on another display {Name(panel: false)}");
        stage.PetView.Track(Middle() + new Vector(100, -40));
        Require(Name() == "card", "the pointer at the right shows " + Name());
        stage.PetView.Track(null);
        Require(Name() == "block", "off the panel the pet shows " + Name());
        stage.PetView.Track(Middle() + new Vector(-100, 0));
        Close();
        Require(Name() == "block", "closed, the pet keeps the pointer's picture");
        string? Way(Vector v, params string[] keys) => PetState.Direction(keys.ToDictionary(k => k, k => k), v);
        string[] four = ["left", "right", "above", "below"], eight = [.. Pet.PointerKeys.Skip(2)];
        Require(Way(new(0, -10), "left", "right") == "left" && Way(new(1, -10), "left", "right") == "right" && Way(new(-1, -10), "left", "right") == "left", "left or right straight above");
        Require(Way(new(10, -10), four) == "right" && Way(new(-10, 10), four) == "left" && Way(new(1, -10), four) == "above" && Way(new(2, 10), four) == "below", "a tie does not go to the one closer to horizontal");
        Require(Way(new(10, -10), eight) == "above-right" && Way(new(-10, 1), eight) == "left" && Way(new(3, 10), eight) == "below" && Way(new(10, 3), eight) == "right" && Way(new(-10, 10), eight) == "below-left",
            "eight directions do not each cover 45 degrees");
        Require(Way(new(5, 5), "over", "pressed") is null, "the pet has a direction without one");

        // On the pet: over, pressed, and the clicks in a row with their fallback to fewer clicks. A click does nothing else.
        Motion.Refresh(userReduce: false);
        stage.WearPet(p => p with { States = Named(("rest", "block")), Moves = Sequences(), Pointer = Named(("over", "block-up"), ("pressed", "card")), Follow = Named() });
        Open();
        stage.PetView.Track(Middle());
        Require(Name() == "block-up", "the pointer on the pet shows " + Name());
        Require(stage.PetView.Press(Middle()) && Name() == "card", "pressed, the pet shows " + Name());
        Require(stage.PetView.Release(Middle()) && Name() == "block-up", "let go, the pet shows " + Name());
        stage.PetView.Track(far);
        Require(Name() == "block", "the pointer off the pet leaves " + Name());
        Close();
        long now = 0;
        pet.Now = () => now;
        var started = 0;
        void Count(bool settled) { if (!settled) started++; }
        pet.Repainted += Count;
        stage.WearPet(p => p with { States = Named(("rest", "block")), Moves = Sequences(("click", "block-up", 1000), ("click-3", "card", 1000)), Pointer = Named(), Follow = Named() });
        Open();
        string Click(long time)
        {
            now = time;
            Require(stage.PetView.Press(Middle()) && stage.PetView.Release(Middle()), "a click on the pet is not taken");
            Settle();
            return Name();
        }
        started = 0;
        var row = new[] { Click(0), Click(400), Click(800), Click(1200), Click(1600), Click(2000), Click(2600) };
        Require(row.SequenceEqual(["block-up", "block-up", "card", "card", "card", "card", "block-up"]) && started == 7, $"clicks in a row play {string.Join(", ", row)}, {started} sequences");
        Require(shell.Mode == ShellMode.Expanded, "a click on a pet in the panel closes it");
        Require(!stage.PetView.Press(far) && !stage.PetView.Release(far), "a click beside the pet is taken");
        Close();
        Wait(() => !pet.IsMoving, "a click's sequence does not end");

        // The pointer's events: pointer-move waits while a sequence plays, and nothing comes while the pet is on the pill.
        stage.WearPet(p => p with { States = Named(("rest", "block")), Moves = Sequences(("pointer-in", "card", 300), ("pointer-move", "block-up", 30), ("pointer-out", "card", 30)), Pointer = Named(), Follow = Named() });
        stage.PetView.Track(Middle());
        Settle();
        Require(!pet.IsMoving, "the pointer on a pet on the pill plays a sequence");
        Open();
        started = 0;
        stage.PetView.Track(far);
        stage.PetView.Track(Middle());
        Require(started == 1 && Name() == "card", "the pointer coming onto the pet plays " + Name());
        stage.PetView.Track(Middle() + new Vector(1, 0));
        Require(started == 1 && Name() == "card", "pointer-move ends the sequence that plays");
        Wait(() => !pet.IsMoving, "pointer-in does not end");
        stage.PetView.Track(Middle() + new Vector(2, 0));
        Require(started == 2 && Name() == "block-up", "pointer-move plays " + Name());
        stage.PetView.Track(far);
        Require(started == 3 && Name() == "card", "the pointer leaving the pet plays " + Name());
        Close();
        Wait(() => !pet.IsMoving, "pointer-out does not end");
        pet.Repainted -= Count;
        pet.Now = () => Environment.TickCount64;

        // Events: each plays its sequence; the moments the pet wants are its own; reduced motion plays nothing.
        var moments = Pet.Events.Where(e => !Pet.IsPointerEvent(e) && e is not ("song" or "panel-opened" or "panel-closed" or "edit-started" or "edit-ended")).ToArray();
        stage.WearPet(p => p with { Moves = Pet.Events.Where(e => !Pet.IsPointerEvent(e)).ToDictionary(e => e, e => (IReadOnlyList<MoveStep>)[new MoveStep("card", 30)]), Pointer = Named(), Follow = Named() });
        Require(moments.All(pet.Moments.Wants) && !pet.Moments.Wants("click"), "the moments wanted are not the pet's");
        foreach (var e in moments)
        {
            pet.Moments.Raise(e);
            Require(pet.IsMoving && Name() == "card", e + " plays nothing");
            Wait(() => !pet.IsMoving, e + " does not end");
        }
        void Plays(Action act, string e) { act(); Require(pet.IsMoving && Name(panel: false) == "card", e + " plays nothing"); Wait(() => !pet.IsMoving, e + " does not end"); }
        Plays(() => shell.OpenPanel(), "panel-opened");
        Plays(() => shell.IsEditMode = true, "edit-started");
        Plays(() => shell.IsEditMode = false, "edit-ended");
        Plays(shell.ClosePanel, "panel-closed");
        Settle();
        Motion.Refresh(userReduce: true);
        pet.Moments.Raise("muted");
        Require(!pet.IsMoving, "with reduced motion an event plays a sequence");
        stage.WearPet(stage.Pet);
        Require(!pet.Moments.Wants("muted"), "a pet without the sequence still wants the moment");

        // A slider: followed while the user moves it and not while it moves by itself, back 800 later, and not with reduced motion.
        Motion.Refresh(userReduce: false);
        stage.WearPet(p => p with { Follow = Named(("slider", "block-up"), ("card", "card")) });
        Open();
        var spot = stage.PetView.At.Place;
        var slider = Descendants(w.TabHost).OfType<Slider>().Single(s => s.IsVisible);
        var thumb = Grip.Of(slider)!;
        slider.Value = 70;
        Settle();
        Settle();
        Require(!shell.Follower.Following && stage.PetView.At.Place == spot, "a slider that moves by itself is followed");
        void OnGrip(string when)
        {
            var grip = thumb.TransformToAncestor(w.RootElement).TransformBounds(new Rect(thumb.RenderSize));
            var on = stage.PetView.At.Place;
            Require(shell.Follower.Following && Math.Abs(on.X + on.Width / 2 - (grip.X + grip.Width / 2)) < 1 && Math.Abs(on.Y - (grip.Y + grip.Height / 2 - 42)) < 1 && Name() == "block-up",
                $"{when}: the pet is at {on}, the grip at {grip}, with {Name()}");
        }
        Grip.Moved(thumb);
        Settle();
        Require(stage.PetView.Gliding, "the pet jumps onto the slider");
        Wait(() => !stage.PetView.Gliding, "the pet does not arrive on the slider");
        OnGrip("there");
        slider.Value = 20;
        Settle();
        Grip.Moved(thumb);
        Settle();
        var moved = Environment.TickCount64;
        OnGrip("with the grip");
        Wait(() => !shell.Follower.Following && !stage.PetView.Gliding, "the pet does not go back from the slider");
        Require(Environment.TickCount64 - moved >= 750 && stage.PetView.At.Place == spot && Name() == "block", $"back from the slider after {Environment.TickCount64 - moved} ms, the pet is at {stage.PetView.At.Place}, not {spot}");
        // On the Media tab too. Another tab ends it at once.
        shell.Presentation.SetTab("media", true);
        shell.SelectTab("media");
        Settle();
        Settle();
        var onHome = (slider, thumb);
        slider = Descendants(w.TabHost).OfType<Slider>().Single(d => d.IsVisible);
        thumb = Grip.Of(slider)!;
        Wait(() => VisualTreeHelper.GetParent(slider) is Border { RenderTransform: TranslateTransform { X: 0, Y: 0 } }, "the tab does not arrive");
        Grip.Moved(thumb);
        Settle();
        Wait(() => shell.Follower.Following && !stage.PetView.Gliding, "a slider on the Media tab is not followed");
        OnGrip("on the Media tab");
        shell.SelectTab("home");
        Settle();
        Require(!shell.Follower.Following && !stage.PetView.Gliding && stage.PetView.At.Place == spot && Name() == "block", $"after a tab switch the pet is at {stage.PetView.At.Place}, not {spot}");
        (slider, thumb) = onHome;
        shell.Presentation.SetTab("media", false);
        Settle();
        Motion.Refresh(userReduce: true);
        Grip.Moved(thumb);
        Settle();
        Settle();
        Require(!shell.Follower.Following && stage.PetView.At.Place == spot, "with reduced motion a slider is followed");

        // Edit mode: the pet stays in its place until a card is dragged, jumps onto that one and stays there, hides with the card's edge out of
        // view, and goes back after. It never takes the pointer from the cards.
        Motion.Refresh(userReduce: false);
        Require(w.RootElement.InputHitTest(Middle()) == stage.PetView, "before edit mode the pet does not take the pointer");
        shell.IsEditMode = true;
        Settle();
        Settle();
        Require(stage.PetView.At == (spot, 1.0) && !shell.Follower.Following, $"in edit mode the pet is at {stage.PetView.At}, not in its place at {spot}");
        Require(w.RootElement.InputHitTest(Middle()) != stage.PetView, "in edit mode the pet takes the pointer");
        CardHost Card(string id) => Descendants(w.TabHost).OfType<CardHost>().Single(c => c.Descriptor.Id == id);
        var one = Card("one");
        shell.Follower.Lift(one);
        Settle();
        Point Edge() => one.TransformToAncestor(w.RootElement).Transform(new Point(one.ActualWidth / 2, 0));
        bool OnOne() { var p = stage.PetView.At.Place; return Math.Abs(p.X + p.Width / 2 - Edge().X) < 3 && Math.Abs(p.Y - (Edge().Y - 40)) < 3 && stage.PetView.At.Opacity == 1; }
        Require(OnOne() && Name() == "card", $"the pet does not ride the dragged card: it is at {stage.PetView.At.Place}, the card's edge at {Edge()}, with {Name()}");
        var shift = (TranslateTransform)((TransformGroup)one.RenderTransform).Children[2];
        var rides = stage.PetView.At.Place.X;
        shift.X += 30;
        Settle();
        Require(stage.PetView.At.Place.X - rides is > 27 and < 33, $"the pet is not moved with its card: {stage.PetView.At.Place.X - rides}");
        shift.X -= 30;
        shell.Follower.Drop();
        Settle();
        Require(OnOne() && Name() == "block", "after the drop the pet leaves the card, or keeps the picture for following");
        var home = Descendants(w.TabHost).OfType<HomeView>().Single();
        home.ScrollToVerticalOffset(40);
        Settle();
        Settle();
        Require(stage.PetView.At.Opacity == 0, $"the pet shows with its card's edge out of view: Home is scrolled {home.VerticalOffset}, the edge at {one.TransformToAncestor(home).Transform(new Point(one.ActualWidth / 2, 0))}");
        home.ScrollToVerticalOffset(0);
        Settle();
        Settle();
        Require(OnOne(), "the pet does not come back with its card's edge");
        shell.IsEditMode = false;
        Settle();
        Wait(() => !stage.PetView.Gliding && !shell.Follower.Following, "the pet does not go back after edit mode");
        Require(stage.PetView.At == (spot, 1.0), $"after edit mode the pet is at {stage.PetView.At}, not {spot}");

        // Nothing is left running.
        Close();
        Wait(() => !pet.IsMoving && !stage.PetView.Gliding, "something still moves after the panel closed");
        Require(!shell.Follower.Following, "something still follows after the panel closed");
        Motion.Refresh(userReduce: true);
        stage.WearPet((Pet?)null);
    }
}
