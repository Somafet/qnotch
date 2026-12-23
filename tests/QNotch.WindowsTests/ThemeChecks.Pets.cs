using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QNotch.Core;
using QNotch.Interop;
using QNotch.Shell;
using QNotch.Shell.Settings;
using QNotch.Theme;

/// <summary>The pet (spec/pets.md, Checks): where it sits on the pill and in the panel, with every style, and the Pet row of Settings.</summary>
internal static partial class ThemeChecks
{
    /// <summary>The pet that ships with the app: it reads, every picture decodes and is used, and it can do what a pet can.</summary>
    public static void BuiltInPet()
    {
        foreach (var id in PetChoice.BuiltIns)
        {
            var pet = Pet.BuiltIn(id);
            Require(pet.Prepare(out var at), $"{id}: a damaged picture at {at}");
            Require(pet.AllPictures.Order().SequenceEqual(pet.Pictures.Keys.Order()), $"{id}: pictures nothing shows: {string.Join(", ", pet.Pictures.Keys.Except(pet.AllPictures))}");
            Require(pet.States.ContainsKey("rest") && pet.States.ContainsKey("agent-waiting") && pet.Follow.Count == 2 && pet.TakesPointer, $"{id} does not react to everything");
            pet.Release();
        }
        Require(Pet.BuiltIn("notch-cat").Name == "Notch Cat" && PetChoice.Ids is ["none", "notch-cat", "pack-1", ..], "the built-in pet is another");
        foreach (var id in PetChoice.Ids) Require(AnalyticsCatalog.Pet(id) == (id.StartsWith(SurfaceStyles.PackPrefix) ? "collection" : id), $"{id} is counted as {AnalyticsCatalog.Pet(id)}");
        Require(AnalyticsCatalog.Pet("Block") is null, "a name could be sent");
    }

    /// <summary>The pet on the pill: its place with every style, the room it gets, its pictures and moves, and where it does not show.</summary>
    static void PetOnPill(PictureStage stage)
    {
        var (w, pet) = (stage.Window, stage.Shell.Pet);
        ImageSource Picture(string name) => stage.Pet.Pictures[name].Image;
        Rect Content() => w.PillStrip.TransformToAncestor(w.RootElement).TransformBounds(new Rect(w.PillStrip.RenderSize));
        void OnPill(string when, int width = 44, int height = 44)
        {
            var (pill, at) = (stage.Surface, stage.PetView.At);
            Require(at.Opacity == 1 && Math.Abs(at.Place.X - (pill.Left + 8)) < 0.6 && at.Place.Y == 0 && at.Place.Size == new Size(width, height), $"{when}: the pet is at {at.Place}, the pill at {pill}");
            Require(Content().Left >= at.Place.Right - 0.6 && Content().Right <= pill.Right + 0.6, $"{when}: the content is at {Content()}, the pet at {at.Place}, the pill at {pill}");
        }
        stage.Wear(null);
        var usual = w.PillStrip.Margin;
        var plain = stage.Surface.Width;
        Require(stage.PetView.At == (Rect.Empty, 0.0) && stage.PetView.Ledge.Place == default, "without a pet something is drawn");
        stage.WearPet(stage.Pet);
        OnPill("Default");
        Require(stage.Surface.Width - plain is > 30 and < 42 && w.PillStrip.Margin == new Thickness(8 + 44, usual.Top, usual.Right, usual.Bottom) && w.PeekStrip.Margin.Left == 8 + 44 + 4, "the pill or a peek does not make room for the pet");
        Require(pet.Picture() == Picture("block") && UIElementAutomationPeer.CreatePeerForElement(stage.PetView) is null, "the pet at rest has another picture, or a name");

        // Any style: the pet is the same, and so is what the style brings.
        foreach (var style in new[] { SurfaceStyles.BuiltIn("midnight"), SurfaceStyles.BuiltIn("frost"), stage.Theme })
        {
            stage.WearPet((Pet?)null);
            stage.Wear(style);
            var (shown, below, back) = (stage.Shown(w.PillStrip), stage.Shown(w.GlanceStrip), w.Surface.Background.ToString());
            stage.WearPet(stage.Pet);
            OnPill(style.Name);
            Require(pet.Picture() == Picture("block") && stage.Shown(w.PillStrip) == shown && stage.Shown(w.GlanceStrip) == below && w.Surface.Background.ToString() == back, $"{style.Name}: the pet changes the style, or the style the pet");
        }
        // Every size begins at the same place.
        stage.WearPet(p => p with { Width = 112, Height = 62, Feet = 50 });
        OnPill("the largest pet", 112, 62);
        stage.WearPet(p => p with { Width = 1, Height = 1, Feet = 1 });
        OnPill("the smallest pet", 1, 1);

        // More than the widest pill has room for: all of it smaller, nothing cut, the pet as large as before.
        stage.Wear(null);
        var words = Descendants(w.PillStrip).OfType<TextBlock>().Single(t => t.Text == "stats");
        foreach (var pets in new[] { true, false })
        {
            stage.WearPet(pets ? stage.Pet with { Width = 112 } : null);
            words.Text = new string('W', 70);
            Settle();
            Settle();
            Require(w.PillStrip.LayoutTransform is ScaleTransform { ScaleX: > 0.5 and < 1 } && Content().Right <= stage.Surface.Right && Content().Left >= stage.Surface.Left, $"a full pill ends at {stage.Surface.Right}, its content at {Content()}");
            if (pets) Require(stage.PetView.At.Place.Size == new Size(112, 44), "a full pill makes the pet smaller");
            words.Text = "stats";
            Settle();
            Settle();
            Require(w.PillStrip.LayoutTransform.Value.IsIdentity, "the content stays small");
        }

        stage.Wear(stage.Theme);
        stage.WearPet(stage.Pet);
        stage.States["cpu-high"].Set(true, "CPU 92%");
        Settle();
        Require(pet.Picture() == Picture("block"), "a state without a picture does not show the one of rest");
        stage.States["timer-ended"].Set(true, "Time is up");
        Settle();
        Require(pet.Picture() == Picture("block-up"), "a state does not show its picture");
        OnPill("after the content changed");
        stage.Clear();

        // What hangs out takes the pointer; what is on the pill leaves it to the pill.
        var hang = stage.PetView.At.Place;
        bool Takes(double y) => w.RootElement.InputHitTest(new Point(hang.X + hang.Width / 2, y)) == stage.PetView;
        Require(Takes(NotchWindow.PillH + 3) && !Takes(20), "the pet takes the pointer on the pill, or not where it hangs out");

        // The outline: 1 around the picture, in the text color at 25%, and nothing on it.
        var line = pet.Outline(Colors.White)!;
        Require(line.PixelWidth == 2 * 46 && line.PixelHeight == 2 * 46 && Pixel(line, 46, 60).A == 0 && Pixel(line, 0, 0).A == 0, "the outline is on the picture, or another size");
        var most = Enumerable.Range(0, line.PixelHeight).Max(y => Pixel(line, 46, y).A);
        Require(most is >= 60 and <= 64, $"the outline is {most / 255.0:P0} of the ink");

        // A move: the steps, then the state's picture, and nothing left.
        var seen = new List<string>();
        void Note(bool settled) => seen.Add((settled ? "= " : "") + stage.Pet.Pictures.First(p => p.Value.Image == pet.Picture()).Key);
        void Until(Func<bool> done) { var until = Environment.TickCount64 + 5000; while (!done()) { Require(Environment.TickCount64 < until, "a move does not end: " + string.Join(", ", seen)); Settle(); Thread.Sleep(1); } }
        pet.Repainted += Note;
        Motion.Refresh(userReduce: false);
        var playing = stage.States["playing"];
        playing.Set(true, "A");
        playing.Renew();
        Settle();
        Require(pet.IsMoving, "another song starts no move");
        var began = Environment.TickCount64;
        Until(() => !pet.IsMoving);
        Require(seen.SequenceEqual(["block-up", "block", "= block"]), "the move was " + string.Join(", ", seen));
        Require(Environment.TickCount64 - began is >= 140 and < 1500, $"a move of 210 ms took {Environment.TickCount64 - began} ms");
        seen.Clear();
        playing.Set(true, "A, live"); // the same song: its text alone is no reason to move
        Settle();
        Require(!pet.IsMoving && seen.Count == 0, "a new text starts a move");
        playing.Renew();
        Settle();
        stage.States["timer-ended"].Set(true, "Time is up");
        Settle();
        Require(!pet.IsMoving && seen[^1] == "= block-up", "a new state does not end the move: " + string.Join(", ", seen));
        stage.Clear();
        Motion.Refresh(userReduce: true);
        seen.Clear();
        playing.Set(true, "B");
        playing.Renew();
        Settle();
        Require(!pet.IsMoving && seen.SequenceEqual(["= block"]), "with reduced motion: " + string.Join(", ", seen));
        stage.Clear();
        seen.Clear();
        for (var until = Environment.TickCount64 + 300; Environment.TickCount64 < until; Thread.Sleep(5)) Settle();
        Require(seen.Count == 0, "the pet is drawn again while nothing happens");
        pet.Repainted -= Note;

        // Where there is no pill there is no pet.
        w.SetTucked(true);
        Settle();
        Until(() => stage.PetView.At.Opacity == 0);
        Require(!Takes(NotchWindow.PillH + 3), "the pet of the thin line takes the pointer");
        w.SetTucked(false);
        Until(() => stage.PetView.At.Opacity == 1);
        w.EnterGameBar();
        Require(stage.PetView.Visibility == Visibility.Hidden, "the pet is on the game bar");
        w.ExitGameBar();
        Settle();
        Require(stage.PetView.Visibility == Visibility.Visible, "the pet does not come back after the game bar");
        OnPill("after the game bar");

        // Another display: the same line, pet and state, and room for what hangs out.
        stage.States["timer-ended"].Set(true, "Time is up");
        var satellite = new Satellite(w, Monitors.Get(0), stage.Segments, stage.Shell.Presentation, pet) { Number = 2 };
        satellite.ApplyStyle(stage.Theme.Pictures!.Pill, stage.Shell.States);
        satellite.Show();
        Settle();
        var surface = satellite.Surface.TransformToAncestor((Visual)satellite.Content).TransformBounds(new Rect(satellite.Surface.RenderSize));
        var there = satellite.PetView.At;
        Require(Math.Abs(there.Place.X - (surface.Left + 8)) < 0.6 && there.Place.Y == 0 && there.Opacity == 1 && satellite.ActualHeight >= 45, $"on another display the pet is at {there.Place}, the pill at {surface}, the window {satellite.ActualHeight} high");
        Require(Descendants(satellite).OfType<TextBlock>().Any(t => t.IsVisible && t.Text == "Time is up"), "another display shows another line");
        satellite.Close();
        stage.Clear();
    }

    /// <summary>The pet in the open panel: one place, whatever the panel shows, and the way there.</summary>
    static void PetInPanel(PictureStage stage)
    {
        var (w, shell) = (stage.Window, stage.Shell);
        double Card() => Descendants(w.TabHost).OfType<CardHost>().Select(c => NotchWindow.LayoutPoint(c, w.PanelLayer).Y).Min();
        void Open(string tab = "home") { shell.SelectTab(tab); shell.OpenPanel(); Settle(); Settle(); Require(shell.Mode == ShellMode.Expanded && w.Surface.ActualWidth == 720, "the panel is not open"); }
        void Close() { shell.ClosePanel(); Settle(); }
        void Sits(string when, bool ledge, double size = 1)
        {
            Settle();
            var (panel, at, line) = (stage.Surface, stage.PetView.At, stage.PetView.Ledge);
            Require(at.Opacity == 1 && stage.PetView.InPanel && Math.Abs(at.Place.X - (panel.Left + 23)) < 0.6 && Math.Abs(at.Place.Y + 40 * size - (panel.Top + 58)) < 0.6, $"{when}: the pet is at {at}, the panel at {panel}");
            Require(line.Opacity == (ledge ? 1 : 0) && (!ledge || Math.Abs(line.Place.X - (panel.Left + 17)) < 0.6 && Math.Abs(line.Place.Y - (panel.Top + 58)) < 0.6 && line.Place.Size == new Size(at.Place.Width + 12, 1)), $"{when}: the ledge is at {line}");
        }

        stage.Wear(stage.Theme);
        stage.WearPet(stage.Pet);
        Open();
        Sits("on Home", ledge: false);
        Require(Card() == PetLayer.FeetLine, $"the first card begins at {Card()}, not under the feet");
        Require(!w.ProfileArea.IsVisible, "the profile is still there");
        var pet = stage.PetView.At.Place;
        Require(w.RootElement.InputHitTest(new Point(pet.X + 22, pet.Y + 22)) == stage.PetView, "a pet with a picture for the pointer on it does not take the pointer in the panel");
        // What hangs below the feet covers no card's title.
        foreach (var card in Descendants(w.TabHost).OfType<CardHost>().Where(c => c.IsVisible))
        {
            var title = Descendants(card).OfType<TextBlock>().First(t => t.Name == "TitleText");
            Require(NotchWindow.LayoutPoint(title, w.PanelLayer).Y - NotchWindow.LayoutPoint(card, w.PanelLayer).Y >= Pet.MaxBelow, "a card's title begins where a pet may hang");
        }

        // The pointer never sends it away.
        stage.PetView.Track(new Point(pet.X + 22, pet.Y + 30));
        Sits("with the pointer on it", ledge: false);
        stage.PetView.Track(null);

        shell.SelectTab("other");
        Sits("on another tab", ledge: true);
        shell.SelectTab("home");
        shell.IsEditMode = true;
        Sits("while the cards are edited", ledge: false);
        shell.IsEditMode = false;
        var home = Descendants(w.TabHost).OfType<HomeView>().Single();
        home.ScrollToVerticalOffset(40);
        Settle();
        Require(home.VerticalOffset > 0, "Home does not scroll");
        Sits("while Home is scrolled", ledge: true);
        home.ScrollToVerticalOffset(0);
        Settle();
        Sits("at the top again", ledge: false);
        string[] ids = ["one", "two", .. Enumerable.Range(3, 6).Select(i => "row" + i)];
        foreach (var id in ids) stage.Cards.SetVisible(id, false);
        Settle();
        Sits("without a card", ledge: true);
        foreach (var id in ids) stage.Cards.SetVisible(id, true);
        Settle();
        Sits("with cards again", ledge: false);

        // A tab whose text begins at its top leaves room for what hangs below the feet.
        double Text() => NotchWindow.LayoutPoint(Descendants(w.TabHost).OfType<TextBlock>().Single(t => t.Text == "Words at the top"), w.PanelLayer).Y;
        shell.Presentation.SetTab("text", true);
        shell.SelectTab("text");
        Settle();
        var lower = Text();
        stage.WearPet((Pet?)null);
        Settle();
        Require(lower - Text() == PetLayer.TextRoom && w.ProfileArea.IsVisible && stage.PetView.At == (Rect.Empty, 0.0) && stage.PetView.Ledge.Opacity * stage.PetView.Ledge.Place.Width == 0, $"without a pet the text is at {Text()}, with one at {lower}, or the profile does not come back");
        shell.SelectTab("home");
        Close();

        // The largest pet and any number of tabs: the strip keeps its distance from it and from the buttons.
        foreach (var id in PictureStage.ExtraTabs) shell.Presentation.SetTab(id, false);
        stage.WearPet(p => p with { Width = 112, Height = 48 });
        Open();
        for (var tabs = 2; tabs <= 13; tabs++)
        {
            if (tabs > 2) shell.Presentation.SetTab(PictureStage.ExtraTabs[tabs - 3], true);
            Settle();
            Settle();
            var (strip, buttons) = (NotchWindow.LayoutPoint(w.TabsArea, w.PanelLayer).X, NotchWindow.LayoutPoint(w.PanelActions, w.PanelLayer).X);
            Require(w.TabStrip.Children.OfType<FrameworkElement>().Count(b => b.IsVisible) == tabs && strip >= 23 + 112 + 10 && strip + w.TabsArea.ActualWidth <= buttons, $"{tabs} tabs: the strip is at {strip} to {strip + w.TabsArea.ActualWidth}, the buttons at {buttons}");
            Sits($"{tabs} tabs", ledge: false);
        }
        foreach (var id in PictureStage.ExtraTabs) shell.Presentation.SetTab(id, false);
        Close();

        // Its size in the panel: larger there, on the same line, and as in the file on the pill.
        stage.WearPet(p => p with { Width = 22, Height = 22, Feet = 20, PanelSize = 200 });
        Open();
        Sits("twice as large", ledge: false);
        Require(stage.PetView.At.Place.Size == new Size(44, 44), $"in the panel the pet is {stage.PetView.At.Place.Size}");
        Close();
        Require(stage.PetView.At.Place.Size == new Size(22, 22), $"back on the pill the pet is {stage.PetView.At.Place.Size}");

        // With motion: there and back with the panel, never gone.
        stage.WearPet(stage.Pet);
        Motion.Refresh(userReduce: false);
        var from = stage.PetView.At;
        var places = new List<(double Wide, Rect Place, double Opacity)>();
        void Watch(Func<bool> done)
        {
            places.Clear();
            var until = Environment.TickCount64 + 5000;
            do { Settle(); places.Add((w.Surface.ActualWidth, stage.PetView.At.Place, stage.PetView.At.Opacity)); Thread.Sleep(2); }
            while (!done() && Environment.TickCount64 < until);
        }
        shell.OpenPanel();
        Watch(() => w.Surface.ActualWidth == 720 && places.Count > 3 && places[^1].Place == places[^3].Place && places[^1].Wide == places[^3].Wide);
        Sits("after the panel's movement", ledge: false);
        Require(places.All(p => p.Opacity == 1 && p.Place.Y >= from.Place.Y - 0.6 && p.Place.Y <= 58 - 40 + 0.6), "the pet fades or leaves its way to the panel");
        shell.ClosePanel();
        Watch(() => stage.PetView.At == from);
        Require(stage.PetView.At == from && places.All(p => p.Opacity == 1), $"closed again, the pet is at {stage.PetView.At}, not at {from}");

        // A hover and a click on what hangs out open the panel.
        Motion.Refresh(userReduce: true);
        void Raise(RoutedEvent e) => stage.PetView.RaiseEvent(e == Mouse.MouseDownEvent || e == Mouse.MouseUpEvent
            ? new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = e } : new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = e });
        Raise(Mouse.MouseDownEvent);
        Raise(Mouse.MouseUpEvent);
        Settle();
        Require(shell.Mode == ShellMode.Expanded, "a click on the hanging pet does not open the panel");
        Close();
        Raise(Mouse.MouseEnterEvent);
        var dwell = Environment.TickCount64 + 5000;
        while (shell.Mode != ShellMode.Expanded && Environment.TickCount64 < dwell) { Settle(); Thread.Sleep(2); }
        Require(shell.Mode == ShellMode.Expanded, "a hover on the hanging pet does not open the panel");
        Raise(Mouse.MouseLeaveEvent);
        Close();

        // The drop screen takes the panel: no pet on it.
        Open();
        w.CoverPanel(true);
        Require(stage.PetView.Visibility == Visibility.Hidden, "the pet is on the drop screen");
        w.CoverPanel(false);
        Require(stage.PetView.Visibility == Visibility.Visible, "the pet does not come back after the drop screen");
        Close();
    }

    /// <summary>The Pet row: its tiles, that the style and the pet change apart from each other, and what an import does.</summary>
    static void PetTiles(string dir)
    {
        dir = Directory.CreateDirectory(Path.Combine(dir, "pets")).FullName;
        var general = new GeneralSettings();
        var styles = new SurfaceStyles(general, ThemeManager.SetStyle, dir);
        var pets = new PetChoice(general, styles);
        var picker = new PetPicker(pets, styles);
        var host = Show(new StackPanel { Children = { picker } }, 700);
        FrameworkElement? Find(string id) => Descendants(host).FirstOrDefault(e => AutomationProperties.GetAutomationId(e) == id && e.IsVisible);
        string Tiles() => string.Join(" ", Descendants(host).OfType<RadioButton>().Where(t => t.IsVisible).Select(t => AutomationProperties.GetAutomationId(t)[4..] + (t.IsChecked == true ? "*" : "")));
        void Press(string id) { ((RadioButton)Find("pet-" + id)!).IsChecked = true; Settle(); }
        string Name(string id) => UIElementAutomationPeer.CreatePeerForElement(Find("pet-" + id)!).GetName();
        Require(general.Pet == "none" && pets.Current is null && Tiles() == "none* notch-cat" && Name("none") == "None" && Name("notch-cat") == "Notch Cat", "at first the tiles are " + Tiles());
        Require(!Descendants(Find("pet-none")!).OfType<Image>().Any() && Descendants(Find("pet-notch-cat")!).OfType<Image>().Single().Source is BitmapSource, "None shows a pet, or the pet's tile does not");
        Press("notch-cat");
        Require(general.Pet == "notch-cat" && general.Style == "default" && pets.Shown == "notch-cat" && pets.Current == Pet.BuiltIn("notch-cat") && Tiles() == "none notch-cat*", "one click does not choose the pet, or also something else");
        var drawn = ((RadioButton)Find("pet-notch-cat")!).Content;
        styles.Select("lagoon");
        Settle();
        Require(general.Pet == "notch-cat" && !ReferenceEquals(((RadioButton)Find("pet-notch-cat")!).Content, drawn) && Tiles() == "none notch-cat*", "another style changes the pet, or leaves the tiles on the old background");

        // A collection brings its pets' tiles and turns none on.
        Require(styles.Import(Fixture(Blocks)) is null, "the example was refused");
        Settle();
        Require(general.Pet == "notch-cat" && Tiles() == "none notch-cat* pack-1" && Name("pack-1") == "Block, custom", "after an import the tiles are " + Tiles());
        Press("pack-1");
        var block = pets.Current!;
        Require(general.Pet == "pack-1" && block.Name == "Block", "a collection's pet does not show");
        styles.Select("midnight");
        Require(pets.Current == block && new PetChoice(general, new SurfaceStyles(general, _ => { }, dir)).Current?.Name == "Block", "the pet goes with its collection's style, or the next start has none");
        Require(styles.Import(Fixture(Mixed)) is null, "the mixed collection was refused");
        Settle();
        Require(general.Pet == "none" && pets.Current is null && Tiles() == "none* notch-cat pack-1 pack-2", "a pet the new collection does not have stays: " + Tiles());
        // A pet of the same name keeps showing, wherever it is now.
        Press("pack-2");
        var mixed = JsonNode.Parse(File.ReadAllBytes(Fixture(Mixed)))!;
        var hours = mixed["pets"]![1]!.DeepClone();
        hours["name"] = "HOURS";
        mixed["pets"] = new JsonArray(hours);
        var again = Path.Combine(dir, "again.qnotchpack");
        File.WriteAllBytes(again, JsonSerializer.SerializeToUtf8Bytes(mixed));
        Require(styles.Import(again) is null, "the changed collection was refused");
        Settle();
        Require(general.Pet == "pack-1" && pets.Current?.Name == "HOURS" && Tiles() == "none notch-cat pack-1*", "the pet of the same name does not stay: " + Tiles());
        Require(styles.Import(Fixture("pictures/valid/colors-only.qnotchpack")) is null, "a collection without pets was refused");
        Settle();
        Require(general.Pet == "none" && Tiles() == "none* notch-cat", "a collection without pets leaves tiles: " + Tiles());
        host.Close();

        // What is saved and cannot show is None and stays saved. A damaged one too.
        foreach (var saved in new[] { "pack-3", "parrot", "" })
        {
            var settings = new GeneralSettings { Pet = saved };
            Require(new PetChoice(settings, new SurfaceStyles(settings, _ => { }, dir)) is { Selected: "none", Current: null } && settings.Pet == saved, $"'{saved}' is not None, or is not kept");
        }
        File.Copy(Fixture("pictures/invalid/pet-picture-damaged.qnotchpack"), Path.Combine(dir, "collection.qnotchpack"), overwrite: true);
        var damaged = new GeneralSettings { Pet = "pack-1" };
        Require(new PetChoice(damaged, new SurfaceStyles(damaged, _ => { }, dir)) is { Selected: "none", Current: null } && damaged.Pet == "pack-1", "a damaged pet shows");

        // A start reads the collection only for a style or a pet of it.
        File.Copy(Fixture(Blocks), Path.Combine(dir, "collection.qnotchpack"), overwrite: true);
        var idle = new GeneralSettings { Pet = "notch-cat" };
        var unread = new SurfaceStyles(idle, _ => { }, dir);
        _ = new PetChoice(idle, unread);
        Require(unread.CollectionIsUnread, "a start with the built-in pet reads the collection");
        var used = new GeneralSettings { Pet = "pack-1" };
        Require(new PetChoice(used, new SurfaceStyles(used, _ => { }, dir)).Current is { Name: "Block" }, "a start with a collection's pet does not show it");
    }
}
