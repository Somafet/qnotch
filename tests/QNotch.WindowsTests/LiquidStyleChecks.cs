using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QNotch.Core;
using QNotch.Interop;
using QNotch.Modules;
using QNotch.Shell;
using QNotch.Shell.Settings;
using QNotch.Theme;
using QNotch.Theme.Liquid;

/// <summary>
/// Liquid Glass as a style (spec/themes.md, Liquid Glass (Windows)): what is saved, that only the user's own choice in Settings turns it on, the tile, and Frost
/// in its place. No capture can start here: every try meets a failure put in its place. Pictures go to QNOTCH_TEST_PICTURES when that is set.
/// </summary>
internal static class LiquidStyleChecks
{
    const string Id = SurfaceStyles.LiquidId;

    /// <summary>Storage, the old switch, files, setup codes and the wording.</summary>
    public static void Rules()
    {
        static GeneralSettings Read(string json) => JsonSerializer.Deserialize<GeneralSettings>(json, SettingsStore.Json)!;
        static string Write(GeneralSettings g) => JsonSerializer.Serialize(g, SettingsStore.Json);
        Require(Id == "liquid-glass" && new GeneralSettings().Style == "default" && !Write(new GeneralSettings()).Contains("Liquid", StringComparison.OrdinalIgnoreCase), "a new installation knows of Liquid Glass");

        // The old switch on top of Frost: once, only with Frost, only when it was on, and it never comes back.
        foreach (var (style, old, want) in new[]
        {
            ("\"frost\"", "true", Id), ("\"frost\"", "false", "frost"), ("\"frost\"", "null", "frost"), ("\"frost\"", "\"true\"", "frost"), ("\"frost\"", "1", "frost"), ("\"frost\"", "{\"a\":[1]}", "frost"),
            ("\"default\"", "true", "default"), ("\"lagoon\"", "true", "lagoon"), ("\"custom\"", "true", "custom"), ("\"pack-2\"", "true", "pack-2"), ("\"Frost\"", "true", "Frost"), ("7", "true", "default"),
        })
        {
            var g = Read($"{{ \"Style\": {style}, \"LiquidGlass\": {old}, \"HoverDwellMs\": 321 }}");
            Require(g.MoveLiquidGlass() == (old != "null") && g.Style == want && g.HoverDwellMs == 321, $"{style} with the old switch {old} becomes {g.Style}");
            var saved = Write(g);
            Require(!saved.Contains("LiquidGlass") && !g.MoveLiquidGlass() && Read(saved) is var again && !again.MoveLiquidGlass() && again.Style == want, $"{style} with the old switch {old} is moved more than once");
        }
        Require(Read("{ \"LiquidGlass\": true }") is var none && none.MoveLiquidGlass() && none.Style == "default", "the old switch alone turns a style on");
        var back = Read("{ \"Style\": \"frost\", \"LiquidGlass\": true }");
        back.MoveLiquidGlass();
        back.Style = "frost"; // the user goes back to Frost
        Require(Read(Write(back)) is var stays && !stays.MoveLiquidGlass() && stays.Style == "frost", "after going back to Frost, the old switch turns Liquid Glass on again");

        // Setup codes: none carries it, a made-up one cannot turn it on, and one applied over it leaves it alone.
        var sections = SetupCode.ShellSections;
        SettingsStore Store(GeneralSettings g)
        {
            var store = new SettingsStore { ReadOnly = true };
            store.Save("general", g);
            foreach (var s in sections.Where(s => s.Id != "general")) store.Save(s.Id, Activator.CreateInstance(s.Shared.Type)!);
            return store;
        }
        string Unpacked(string code)
        {
            using var z = new System.IO.Compression.DeflateStream(new MemoryStream(System.Buffers.Text.Base64Url.DecodeFromChars(code.AsSpan("qnotch-setup-1:".Length))), System.IO.Compression.CompressionMode.Decompress);
            return new StreamReader(z).ReadToEnd();
        }
        var mine = SetupCode.Export(Store(new GeneralSettings { Style = Id }), sections);
        Require(!Unpacked(mine).Contains("liquid", StringComparison.OrdinalIgnoreCase) && !Unpacked(mine).Contains("\"Style\""), "a setup code carries Liquid Glass");
        var forged = JsonNode.Parse(Unpacked(mine))!.AsObject();
        forged["general"]!["Style"] = Id;
        forged["general"]!["LiquidGlass"] = true;
        using var packed = new MemoryStream();
        using (var z = new System.IO.Compression.DeflateStream(packed, System.IO.Compression.CompressionLevel.SmallestSize)) z.Write(System.Text.Encoding.UTF8.GetBytes(forged.ToJsonString()));
        foreach (var (code, had) in new[] { ("qnotch-setup-1:" + System.Buffers.Text.Base64Url.EncodeToString(packed.ToArray()), "frost"), (mine, "frost"), (SetupCode.Export(Store(new GeneralSettings { Style = "frost" }), sections), Id) })
        {
            var plan = SetupCode.Read(code, Store(new GeneralSettings { Style = had }), sections, out var error);
            var after = Read(plan?.Files["general"] ?? throw new InvalidOperationException(error));
            Require(!after.MoveLiquidGlass() && after.Style == had, $"a setup code turns {had} into {after.Style}");
        }

        // No theme file or collection is it, is in it or selects it, and it makes none.
        var dir = Directory.CreateTempSubdirectory("qnotch-liquid-").FullName;
        try
        {
            var general = new GeneralSettings { Style = "lagoon" };
            var styles = new SurfaceStyles(general, _ => { }, dir);
            string File(string name, string text) { var p = Path.Combine(dir, name); System.IO.File.WriteAllText(p, text); return p; }
            var named = SurfaceStyles.BuiltIn("frost") with { Name = "Liquid Glass" };
            Require(styles.Import(File("named.qnotchtheme", named.Write())) is null && styles.Selected == "custom" && !ReferenceEquals(styles.Current, SurfaceStyles.Liquid), "a theme file named Liquid Glass turns it on");
            styles.Select("lagoon");
            foreach (var (what, text) in new[] { ("a material", named.Write().Replace("\"glass\"", "\"liquid\"")), ("a material", named.Write().Replace("\"glass\"", "\"liquid-glass\"")), ("a key", named.Write().Replace("\"sheen\": 60", "\"sheen\": 60,\n  \"liquidGlass\": true")), ("a style", "{\"Style\":\"liquid-glass\"}") })
                Require(styles.Import(File("other.qnotchtheme", text)) is not null && styles.Selected == "lagoon", $"a theme file with {what} for Liquid Glass is imported");
            styles.Select(Id);
            var path = Path.Combine(dir, "out.qnotchtheme");
            Require(styles.Selected == Id && general.Style == Id && !styles.CanExport && styles.Export(path) is { Code: ThemeErrorCode.Export } && !System.IO.File.Exists(path), "Liquid Glass can be exported");
            styles.FrostStandsIn = true;
            Require(!styles.CanExport && styles.Export(path) is not null && !System.IO.File.Exists(path), "Liquid Glass can be exported as Frost while that stands in");
            styles.Select("frost");
            Require(styles.CanExport && styles.Export(path) is null, "Frost cannot be exported");
        }
        finally { Directory.Delete(dir, recursive: true); }

        // Neutral, and safe by the rules every style keeps.
        Require(ThemeFile.Read(System.Text.Encoding.UTF8.GetBytes(SurfaceStyles.Liquid.Write()), out var broken) == SurfaceStyles.Liquid, $"the dark colors break the rules for a style: {broken}");
        foreach (var c in (Color[])[SurfaceStyles.Liquid.Top, SurfaceStyles.Liquid.Bottom, SurfaceStyles.Liquid.Card, SurfaceStyles.Liquid.Border, SurfaceStyles.Liquid.Accent, SurfaceStyles.Liquid.Glass!.RimStart, SurfaceStyles.Liquid.Glass.RimEnd,
            .. from look in new[] { LiquidPalette.OnDark, LiquidPalette.OnLight } from key in look.Keys.Cast<string>() where look[key] is SolidColorBrush && key is not ("DangerBrush" or "SuccessBrush" or "WarningBrush") select ((SolidColorBrush)look[key]).Color])
            Require(Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) <= 8, $"{c} is not neutral");
        Require(ThemeManager.GlassAccent(SurfaceStyles.Liquid.Accent) == SurfaceStyles.Liquid.Accent, "the accent changes on glass");

        // The words.
        var note = L.T("settings.appearance.style.liquid-glass.note");
        foreach (var word in new[] { "Captures the notch's display", "Nothing is saved or sent", "out of screenshots, recordings and screen sharing" }) Require(note.Contains(word, StringComparison.Ordinal), $"the tile does not say \"{word}\"");
        foreach (var state in new[] { "transparency", "contrast", "border", "failed", "exclusion", "os" })
            Require(StylePicker.Reason(state) is { } why && why.EndsWith(", so Frost shows instead.", StringComparison.Ordinal) && new LiquidStatus { State = state }.IsFallback, $"Settings does not say why for {state}");
        Require(new[] { "on", "starting", "style", "off", "game-bar", "diagnostic" }.All(s => StylePicker.Reason(s) is null && !new LiquidStatus { State = s }.IsFallback), "Settings gives a reason where there is none to give");
    }

    /// <summary>The tile and the notch, on the STA thread of an app with the theme loaded. Its windows stay off-screen and are never activated.</summary>
    public static void Run()
    {
        if (!ScreenCapture.OsSupported) return;
        var (open, capture, previous) = (LiquidGlass.Open, CaptureExclusion.IsOn, Analytics.Current);
        var opened = 0;
        var dir = Directory.CreateTempSubdirectory("qnotch-liquid-").FullName;
        LiquidGlass.Open = (_, _, _, _, _) => { Interlocked.Increment(ref opened); throw new LiquidUnavailableException("border", "check: no capture here"); };
        (ThemeManager.TransparencyOffOverride, ThemeManager.ContrastOverride) = (false, false);
        CaptureExclusion.Set(false);
        try
        {
            Tile(dir, () => opened);
            Require(opened == 0, "the picker captures the display");
            Notch(dir, () => opened);
            Alone(dir);
            Names();
        }
        finally
        {
            (LiquidGlass.Open, Analytics.Current) = (open, previous);
            (ThemeManager.TransparencyOffOverride, ThemeManager.ContrastOverride) = (null, null);
            ThemeManager.SetStyle(null);
            CaptureExclusion.Set(capture);
            LiquidStatus.Current.State = "off";
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>The tile selects the style like any other, with one click or key. What it captures is in its tooltip and its help text, and a line shows only when the
    /// glass cannot.</summary>
    static void Tile(string dir, Func<int> opened)
    {
        var general = new GeneralSettings { Theme = ThemeChoice.Dark, Style = "frost" };
        ThemeManager.Apply(general);
        var saves = 0;
        general.PropertyChanged += (_, _) => saves++;
        using var analytics = new Analytics("phc_test", new Uri("https://example.invalid/batch/"), () => true, () => ("distinct", "install", "anonymous"), new HttpClient(new Nowhere()), false);
        Analytics.Current = analytics;
        var styles = new SurfaceStyles(general, ThemeManager.SetStyle, dir);
        var picker = new StylePicker(styles, () => null, _ => null);
        var host = Show(new StackPanel { Margin = new Thickness(28), Children = { picker } }, 700, focus: true);
        FrameworkElement? Part(string id) => Tree(host).FirstOrDefault(e => AutomationProperties.GetAutomationId(e) == id && e.IsVisible);
        RadioButton TileOf(string id) => (RadioButton)Part("style-" + id)!;
        static AutomationPeer Peer(FrameworkElement e) => UIElementAutomationPeer.CreatePeerForElement(e);
        static ISelectionItemProvider Item(RadioButton t) => (ISelectionItemProvider)Peer(t).GetPattern(PatternInterface.SelectionItem);
        static FrameworkElement? Focused() => Keyboard.FocusedElement as FrameworkElement;
        string On() => Focused() is { } f ? AutomationProperties.GetAutomationId(f) : "nothing";
        void Type(Key key)
        {
            var target = Focused()!;
            foreach (var routed in new[] { Keyboard.PreviewKeyDownEvent, Keyboard.KeyDownEvent, Keyboard.PreviewKeyUpEvent, Keyboard.KeyUpEvent })
                target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key) { RoutedEvent = routed });
            Settle();
        }

        // Right after Frost, a radio button with its name and what it does, as large as the others.
        var tiles = Tree(host).OfType<RadioButton>().Where(t => t.IsVisible).ToList();
        Require(tiles.IndexOf(TileOf(Id)) == tiles.IndexOf(TileOf("frost")) + 1, "the tile is not right after Frost");
        var note = L.T("settings.appearance.style.liquid-glass.note");
        Require(Peer(TileOf(Id)) is var peer && peer.GetName() == "Liquid Glass" && peer.GetHelpText() == note && peer.GetAutomationControlType() == AutomationControlType.RadioButton, "the tile is not a radio button with its name and what it does");
        Require(TileOf(Id).ActualWidth == 72 && TileOf(Id).ActualHeight == TileOf("frost").ActualHeight && Tree(TileOf(Id)).OfType<Grid>().Single(g => g.Width == 72) is { ActualHeight: 44 }, "the tile is not as large as the others");
        Require(TileOf(Id).ToolTip is TextBlock { TextWrapping: TextWrapping.Wrap, MaxWidth: 280 } tip && tip.Text == note, "the tooltip does not say what the glass captures");
        var bare = picker.ActualHeight; // the tiles with nothing under them
        Snap(picker, "style-tiles.png");

        // Every way to choose it selects it at once, saves and records it once, and puts nothing under the tiles.
        void Way(string how, Action choose)
        {
            var (had, recorded) = (saves, analytics.Buffered);
            choose();
            Settle();
            Require(styles.Selected == Id && general.Style == Id && saves == had + 1 && analytics.Buffered == recorded + 1 && ReferenceEquals(ThemeManager.Style, SurfaceStyles.Liquid), $"{how} does not select, save and record it once");
            Require(Item(TileOf(Id)).IsSelected && Tree(host).OfType<RadioButton>().Count(t => t.IsChecked == true) == 1, $"{how}: the tile is not the selected one");
            Require(Part("style-export") is null && Part("style-import") is not null, $"{how}: Export is there, or Import is gone");
            Require(picker.ActualHeight == bare && Tree(picker).OfType<Button>().Count(b => b.IsVisible) == 1, $"{how}: {picker.ActualHeight - bare:0.##} of space or a button comes with it");
            if (how == "a click") Snap(picker, "style-liquid-selected.png");
            choose();
            Settle();
            Require(saves == had + 1 && styles.Selected == Id, $"{how}, again: it is saved again");
            styles.Select("frost");
            Settle();
        }
        Way("a click", () => Click(TileOf(Id)));
        Way("assistive technology", () => Item(TileOf(Id)).Select());
        foreach (var key in new[] { Key.Space, Key.Return })
        {
            TileOf("frost").Focus();
            Type(Key.Right);
            Require(On() == "style-" + Id && styles.Selected == "frost", $"Right from Frost goes to {On()}, or selects");
            Way(key.ToString(), () => { TileOf(Id).Focus(); Type(key); Require(On() == "style-" + Id, "the focus leaves the tile for " + On()); });
        }
        Click(TileOf(Id));
        Settle();

        // Why it cannot show, announced; gone with the reason.
        foreach (var state in new[] { "border", "failed", "transparency", "contrast" })
        {
            LiquidStatus.Current.State = state;
            Settle();
            Require(((TextBlock)Part("liquid-glass-reason")!).Text == StylePicker.Reason(state) && AutomationProperties.GetLiveSetting(Part("liquid-glass-reason")!) == AutomationLiveSetting.Polite, $"{state}: the picker does not say why");
            Require(Math.Abs(picker.ActualHeight - bare - 8 - Part("liquid-glass-reason")!.ActualHeight) < 0.6, $"{state}: the reason takes {picker.ActualHeight - bare:0.##}");
            if (state == "failed") Snap(picker, "style-liquid-failed.png");
        }
        LiquidStatus.Current.State = "on";
        Settle();
        Require(Part("liquid-glass-reason") is null && picker.ActualHeight == bare, "the reason or its space stays");

        LiquidStatus.Current.State = "failed";
        Click(TileOf("lagoon"));
        Settle();
        Require(styles.Selected == "lagoon" && Part("liquid-glass-reason") is null && Part("style-export") is not null && picker.ActualHeight == bare, "another style does not take its place at once");
        LiquidStatus.Current.State = "off";
        host.Close();
    }

    /// <summary>The notch follows the style: nothing runs with another one, Frost stands in when the glass cannot show, and switching away ends it.</summary>
    static void Notch(string dir, Func<int> opened)
    {
        var general = new GeneralSettings { Theme = ThemeChoice.Dark, Style = "frost" };
        var styles = new SurfaceStyles(general, ThemeManager.SetStyle, dir);
        var frost = SurfaceStyles.BuiltIn("frost");
        var w = new NotchWindow { Offscreen = true };
        w.InitHandle();
        CaptureExclusion.Cover(w);
        w.FollowLiquidStyle(general, styles);
        var status = LiquidStatus.Current;
        void Nothing(string what, ThemeFile? wears) => Require(w.Liquid is null && w.LiquidHost is null && !w.IsLiquid && !CaptureExclusion.IsOn && !CaptureExclusion.IsExcluded(w.Hwnd) && ReferenceEquals(ThemeManager.Style, wears), $"{what}: something of the glass runs, or the notch wears {ThemeManager.Style?.Name}");
        foreach (var id in SurfaceStyles.BuiltIns.Append("default"))
        {
            styles.Select(id);
            Nothing(id, styles.Of(id));
            Require(status.State == "off", $"{id}: the glass is {status.State}");
        }

        styles.Select(Id);
        Require(w.Liquid is not null && status.State == "starting" && CaptureExclusion.IsExcluded(w.Hwnd) && ReferenceEquals(ThemeManager.Style, SurfaceStyles.Liquid), $"the style does not start the glass ({status.State})");
        // A check's own look at the glass, without a capture: its clear colors are neutral, its dark ones come back.
        w.DressLiquid(true);
        Require(w.FindResource("AccentBrush") is SolidColorBrush accent && accent.Color == SurfaceStyles.Liquid.Accent && w.FindResource(LiquidPalette.SolidCardKey) is SolidColorBrush solid && solid.Color == SurfaceStyles.Liquid.Card
            && w.FindResource("SurfaceRaisedBrush") is SolidColorBrush raised && raised.Color.A == 255, "the clear look has another accent, or no opaque card");
        // Light glass: dark text on the same window, at once and back, and no look of it while the glass does not show.
        w.LiquidToned(true);
        Require(w.FindResource("TextPrimaryBrush") is SolidColorBrush { Color.R: < 20 } && w.FindResource("OnAccentBrush") is SolidColorBrush { Color.R: 255 } && w.TryFindResource(LiquidPalette.LightKey) is not null, "on light glass the text is not dark");
        w.DressLiquid(false);
        Require(w.FindResource("TextPrimaryBrush") is SolidColorBrush { Color.R: > 200 } && w.TryFindResource(LiquidPalette.LightKey) is null, "without the glass its dark text stays");
        w.LiquidToned(false);
        Require(w.FindResource("TextPrimaryBrush") is SolidColorBrush { Color.R: > 200 }, "a late answer puts dark text on the dark style");
        styles.Select("lagoon");
        Nothing("switching away", SurfaceStyles.BuiltIn("lagoon"));
        Require(status.State == "off" && opened() == 0, "switching away leaves the glass " + status.State);

        // Windows' settings, live, both ways.
        styles.Select(Id);
        foreach (var (name, set) in new (string, Action<bool>)[] { ("transparency", v => ThemeManager.TransparencyOffOverride = v), ("contrast", v => ThemeManager.ContrastOverride = v) })
        {
            set(true);
            ThemeManager.RefreshTransparency();
            Nothing(name, frost);
            Require(status.State == name && styles.Selected == Id && general.Style == Id, $"{name}: the style is {styles.Selected}, the glass {status.State}");
            set(false);
            ThemeManager.RefreshTransparency();
            Require(status.State == "starting" && w.Liquid is not null && ReferenceEquals(ThemeManager.Style, SurfaceStyles.Liquid), $"after {name} the glass does not come back ({status.State})");
        }

        // A capture that cannot start: Frost, the style stays selected, no second try until it is chosen again.
        w.Liquid!.Move(w.LiquidNow(LiquidLook.Standard, 1, 0, 0, 760, 430), new LiquidDisplay(1, default, "check", 0));
        w.Liquid.Run(true);
        var until = Environment.TickCount64 + LiquidChecks.LongMs;
        while (status.State != "border") { Require(Environment.TickCount64 < until, "the refusal is never reported"); Settle(); Thread.Sleep(5); }
        Nothing("border", frost);
        var tries = opened();
        Require(styles.Selected == Id && general.Style == Id && tries > 0, "a refused capture changes the style");
        ThemeManager.RefreshTransparency();
        Settle();
        Require(status.State == "border" && opened() == tries, "a refused capture is tried again without being asked");
        styles.Select("frost");
        Nothing("Frost after a refusal", frost);
        styles.Select(Id);
        Require(status.State == "starting" && w.Liquid is not null && ReferenceEquals(ThemeManager.Style, SurfaceStyles.Liquid), $"chosen again it is not tried again ({status.State})");
        w.Close();
        Require(!CaptureExclusion.IsOn && w.Liquid is null, "closing the notch leaves the glass");

        // A diagnostics run wears the style's dark colors and starts nothing.
        var diagnostic = new NotchWindow { Offscreen = true, LiquidForbidden = true };
        ThemeManager.SetStyle(styles.Current);
        diagnostic.InitHandle();
        diagnostic.FollowLiquidStyle(general, styles);
        Require(status.State == "diagnostic" && diagnostic.Liquid is null && !CaptureExclusion.IsOn && ReferenceEquals(ThemeManager.Style, SurfaceStyles.Liquid), "a diagnostics run starts the glass");
        diagnostic.Close();
        styles.Select("default");
    }

    /// <summary>The whole way from a bright notch: the style is chosen, a made-up display gives a picture, and the notch is glass, with nothing of what it wore before. Then
    /// back, and the opaque look where that belongs.</summary>
    static void Alone(string dir)
    {
        var was = LiquidGlass.Open;
        var picture = LiquidStage.Background("mixed", 1);
        LiquidGlass.Open = (d3d, display, _, arrived, _) => new MadeUp(d3d, display, arrived, picture.Width, picture.Height, picture);
        var general = new GeneralSettings { Theme = ThemeChoice.Light, AccentColor = "#FF8800" };
        try
        {
            ThemeManager.Apply(general);
            var styles = new SurfaceStyles(general, ThemeManager.SetStyle, dir);
            ThemeManager.SetStyle(styles.Current);
            NotchWindow w = new() { Offscreen = true };
            var satellite = new Window();
            w.InitHandle();
            ThemeManager.Cover(satellite);
            CaptureExclusion.Cover(w);
            var here = Monitors.Get(0) with { Handle = 1, Device = "check" };
            w.ActiveDisplay = () => here;
            w.Reposition();
            w.FollowLiquidStyle(general, styles);
            // Every color a theme has, from the app's own two lists of them.
            var keys = new[] { "Dark", "Light" }.SelectMany(n => new ResourceDictionary { Source = new Uri($"pack://application:,,,/QNotch;component/Theme/Theme.{n}.xaml") }.Keys.Cast<string>())
                .Concat(Application.Current.Resources.Keys.OfType<string>().Where(k => k.EndsWith("Brush", StringComparison.Ordinal))).Distinct().ToList();
            Require(keys.Count >= 23 && keys.Contains("AccentBrush") && w.Resources.MergedDictionaries.Count == 0, $"{keys.Count} colors, or the bright notch wears a style");
            var bright = keys.ToDictionary(k => k, w.FindResource);
            void Wears(Window worn, bool clear, string what)
            {
                var look = worn.Resources.MergedDictionaries.Single();
                Require(look.MergedDictionaries.Count == 0 && look.Source is null && look.Contains(LiquidPalette.SolidCardKey) == clear && ReferenceEquals(look[ThemeManager.StyleKey], SurfaceStyles.Liquid), $"{what}: the look is laid over another one, or the wrong one");
                foreach (var k in keys) Require(look.Contains(k) && ReferenceEquals(worn.FindResource(k), look[k]) && !ReferenceEquals(look[k], bright[k]), $"{what}: {k} is not the style's own");
                foreach (var k in new[] { "SurfaceRaisedBrush", "WindowBrush" }) Require(look[k] is SolidColorBrush { Color.A: 255, Opacity: 1 }, $"{what}: {k} lets something through");
            }
            foreach (var before in new[] { "default", "frost", "midnight", "default" })
            {
                styles.Select(before);
                styles.Select(Id);
                Wears(w, clear: false, $"after {before}, waiting");
                w.Liquid!.Run(true); // never shown, so it is asked to run by hand
                var until = Environment.TickCount64 + LiquidChecks.LongMs;
                while (LiquidStatus.Current.State != "on") { Require(Environment.TickCount64 < until, $"after {before} no picture comes up ({LiquidStatus.Current.State})"); Settle(); Thread.Sleep(5); }
                Wears(w, clear: true, $"after {before}");
                Wears(satellite, clear: false, $"after {before}, a satellite");
                Require(w.Surface.Background is SolidColorBrush { Color.A: <= 2 } && w.Surface.BorderBrush is SolidColorBrush { Color.A: 0 } && w.Glance.Background is SolidColorBrush { Color.A: <= 2 } && w.GlassSheen.Finish is null && w.GlanceGlassSheen.Finish is null && w.GlassLight.Finish is null,
                    $"after {before} something of a theme is painted on the glass");
                ThemeManager.RefreshTransparency();
                Wears(w, clear: true, "Windows' colors changed");
                // A menu of the notch is opaque.
                var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = w.Surface };
                menu.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.ContextMenu.OpenedEvent));
                var look = menu.Resources.MergedDictionaries.Single();
                Require(!look.Contains(LiquidPalette.SolidCardKey) && ReferenceEquals(look, satellite.Resources.MergedDictionaries.Single()), "a menu of the notch is clear");
                // On light glass every color is there too, and its menus are light and opaque. A satellite stays dark.
                w.LiquidToned(true);
                Wears(w, clear: true, $"after {before}, on light glass");
                Wears(satellite, clear: false, $"after {before}, a satellite of light glass");
                menu.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.ContextMenu.OpenedEvent));
                Require(menu.Resources.MergedDictionaries.Single() is var lit && ReferenceEquals(lit, LiquidPalette.OnLight) && lit["SurfaceRaisedBrush"] is SolidColorBrush { Color: { A: 255, R: > 220 } }, "a menu on light glass is dark or clear");
                w.LiquidToned(false);
                menu.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.ContextMenu.OpenedEvent));
                Require(ReferenceEquals(menu.Resources.MergedDictionaries.Single(), look), "back on dark glass, a menu stays light");
            }
            styles.Select("default");
            Require(w.Resources.MergedDictionaries.Count == 0 && w.Liquid is null && !w.IsLiquid && keys.All(k => ReferenceEquals(w.FindResource(k), bright[k])), "back on Default, something of the glass stays");
            w.Close();
            satellite.Close();
        }
        finally
        {
            LiquidGlass.Open = was;
            ThemeManager.SetStyle(null);
            ThemeManager.Apply(new GeneralSettings { Theme = ThemeChoice.Dark });
        }
    }

    /// <summary>The whole name fits in every language, regular and semibold, without touching the next tile's.</summary>
    static void Names()
    {
        foreach (var language in new[] { "en", "es", "it" })
        {
            using var catalog = JsonDocument.Parse(File.ReadAllBytes(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../..", $"locales/windows/{language}.json"))));
            var strings = catalog.RootElement.GetProperty("strings");
            foreach (var key in new[] { "", ".border", ".contrast", ".failed", ".note", ".transparency" })
                Require(strings.TryGetProperty("settings.appearance.style.liquid-glass" + key, out var text) && text.GetString()!.Length > 0, $"{language} has no text for {key}");
            var name = new TextBlock { Text = strings.GetProperty("settings.appearance.style.liquid-glass").GetString(), FontFamily = (FontFamily)Application.Current.FindResource("UiFont"), FontSize = 12, FontWeight = FontWeights.SemiBold };
            name.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Require(name.DesiredSize.Width <= 84, $"{language}: \"{name.Text}\" is {name.DesiredSize.Width:0} wide and gets cut");
        }
    }

    // ---------- helpers ----------

    sealed class Nowhere : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK));
    }

    /// <summary>What a mouse click does: the toggle, then Click.</summary>
    static void Click(RadioButton tile)
    {
        tile.IsChecked = true;
        tile.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    static void Snap(FrameworkElement e, string name)
    {
        var dir = Environment.GetEnvironmentVariable("QNOTCH_TEST_PICTURES");
        if (string.IsNullOrEmpty(dir)) return;
        var host = Window.GetWindow(e)!;
        host.SetResourceReference(Control.BackgroundProperty, "WindowBrush");
        Settle();
        var content = (FrameworkElement)host.Content;
        var picture = new RenderTargetBitmap((int)(host.ActualWidth * 2), (int)((e.ActualHeight + 56) * 2), 192, 192, PixelFormats.Pbgra32);
        var back = new DrawingVisual();
        using (var dc = back.RenderOpen()) dc.DrawRectangle(host.Background, null, new Rect(0, 0, host.ActualWidth, host.ActualHeight));
        picture.Render(back);
        picture.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using var file = File.Create(Path.Combine(dir, name));
        encoder.Save(file);
    }

    static Window Show(UIElement content, double width, bool focus)
    {
        var w = new Window { Content = content, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Left = -20000, Top = 0, Width = width, Height = 600, ShowInTaskbar = false, ShowActivated = false };
        var handle = new WindowInteropHelper(w).EnsureHandle();
        if (!focus) Native.SetWindowLongPtr(handle, Native.GWL_EXSTYLE, (nint)(Native.GetWindowLongPtr(handle, Native.GWL_EXSTYLE) | Native.WS_EX_NOACTIVATE));
        w.Show();
        Settle();
        return w;
    }

    static IEnumerable<FrameworkElement> Tree(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement e) yield return e;
            foreach (var d in Tree(child)) yield return d;
        }
    }

    static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
