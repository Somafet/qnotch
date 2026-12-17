using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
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
using QNotch.Shell.Diagnostics;
using QNotch.Shell.Settings;
using QNotch.Theme;

/// <summary>Themes (spec/themes.md, Checks): the shared fixtures, importing and choosing, what is saved, the picker, and what a style recolors.</summary>
internal static class ThemeChecks
{
    static readonly string[] BuiltIns = ["midnight", "lagoon", "ember", "orchid", "graphite"];
    static readonly string[] Keys =
        ["SurfaceBrush", "SurfaceRaisedBrush", "CardBrush", "CardHoverBrush", "StrokeBrush", "StrokeStrongBrush", "AccentBrush", "AccentHoverBrush", "AccentSoftBrush", "OnAccentBrush", "ToggleKnobOnBrush",
         "TextPrimaryBrush", "TextSecondaryBrush", "ControlBrush"];

    static string Repository(string path) => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../..", path));
    static string Fixture(string file) => Path.Combine(Repository("tests/fixtures/themes"), file);

    /// <summary>Every shared fixture, the built-in files and round trips.</summary>
    public static void Files()
    {
        using var cases = JsonDocument.Parse(File.ReadAllBytes(Fixture("cases.json")));
        var listed = new List<string>();
        string Listed(JsonElement c)
        {
            listed.Add(c.GetProperty("file").GetString()!);
            return listed[^1];
        }
        static void RoundTrip(ThemeFile t, string name) => Require(ThemeFile.Read(Encoding.UTF8.GetBytes(t.Write()), out _) == t, $"{name} changes when it is written and read again");

        foreach (var c in cases.RootElement.GetProperty("valid").EnumerateArray())
        {
            var file = Listed(c);
            var want = c.GetProperty("theme");
            var t = ThemeFile.Load(Fixture(file), out var error);
            Require(t is not null && error is null, $"{file}: {error}");
            Require(t!.Name == want.GetProperty("name").GetString() && t.Opacity == want.GetProperty("opacity").GetInt32()
                && new[] { ("top", t.Top), ("bottom", t.Bottom), ("card", t.Card), ("border", t.Border), ("accent", t.Accent) }.All(p => Hex(p.Item2) == want.GetProperty(p.Item1).GetString()), $"{file} reads as {t}");
            RoundTrip(t, file);
        }
        foreach (var c in cases.RootElement.GetProperty("invalid").EnumerateArray())
        {
            var file = Listed(c);
            var theme = ThemeFile.Load(Fixture(file), out var error);
            Require(theme is null && error is not null && Code(error.Code) == c.GetProperty("error").GetString()
                && error.Field == (c.TryGetProperty("field", out var field) ? field.GetString() : null), $"{file}: {error}");
        }
        var present = new[] { "valid", "invalid" }.SelectMany(d => Directory.GetFiles(Fixture(d)).Select(f => d + "/" + Path.GetFileName(f)));
        Require(present.Order(StringComparer.Ordinal).SequenceEqual(listed.Order(StringComparer.Ordinal)), "a fixture file is not in cases.json, or is listed twice");

        Require(SurfaceStyles.Ids.SequenceEqual(["default", .. BuiltIns, "custom"]), "the saved values or their order changed");
        Require(Directory.GetFiles(Repository("themes"), "*.json").Select(Path.GetFileNameWithoutExtension).Order().SequenceEqual(BuiltIns.Order()), "themes/ and the built-in styles differ");
        foreach (var id in BuiltIns)
        {
            var theme = SurfaceStyles.BuiltIn(id);
            Require(theme.Name == L.T("settings.appearance.style." + id), $"{id} has the name {theme.Name}");
            Require(theme.Write() == File.ReadAllText(Repository($"themes/{id}.json")).Replace("\r\n", "\n"), $"{id} is not written in its canonical form");
            RoundTrip(theme, id);
        }

        // Half a surrogate pair passes as JSON text in some parsers: refused, never thrown.
        static ThemeError? Refused(string json) => ThemeFile.Read(Encoding.UTF8.GetBytes(json), out var e) is null ? e : null;
        Require(Refused("""{"version":1,"name":"\ud800","top":"#000000","bottom":"#000000","card":"#000000","border":"#000000","accent":"#FFFFFF","opacity":100}""") is { Code: ThemeErrorCode.Name or ThemeErrorCode.NotATheme }, "half a surrogate pair in the name");
        Require(Refused("""{"version":1,"name":"A","top":"\udc00","bottom":"#000000","card":"#000000","border":"#000000","accent":"#FFFFFF","opacity":100}""") is { Code: ThemeErrorCode.Color or ThemeErrorCode.NotATheme }, "half a surrogate pair in a color");
        Require(Refused("""{"version":1,"\ud800":1}""") is { Code: ThemeErrorCode.Fields or ThemeErrorCode.NotATheme }, "half a surrogate pair in a key");
        foreach (var unreadable in new[] { "missing.qnotchtheme", "valid" })
            Require(ThemeFile.Load(Fixture(unreadable), out var e) is null && e == new ThemeError(ThemeErrorCode.Read), $"{unreadable} is not a read error");

        Require(DiagnosticOptions.Parse(["--snapshot", "out", "--style", "lagoon"]) is { Style: "lagoon", RunsOnce: true } && DiagnosticOptions.Parse(["--snapshot", "out"]).Style is null,
            "--style is not read, or a diagnostics run has a style without it");
    }

    /// <summary>Importing, exporting and choosing: what is applied, saved and recorded, and that a failure changes nothing.</summary>
    public static void Selection() => InFolder(dir =>
    {
        var custom = Path.Combine(dir, "custom.qnotchtheme");
        var general = new GeneralSettings { Theme = ThemeChoice.Light, AccentColor = "#B07CFF" };
        Require(general.Style == "default", "a new installation does not start with Default");
        var applied = new List<ThemeFile?>();
        var saves = 0;
        general.PropertyChanged += (_, e) => { Require(e.PropertyName == nameof(GeneralSettings.Style), $"choosing a style changed {e.PropertyName}"); saves++; };
        var transport = new Transport();
        using var analytics = new Analytics("phc_test", new Uri("https://example.invalid/batch/"), () => true, () => ("distinct", "install", "anonymous"), new HttpClient(transport), false);
        var previous = Analytics.Current;
        Analytics.Current = analytics;
        try
        {
            var styles = new SurfaceStyles(general, applied.Add, dir);
            Require(applied is [null] && styles is { Selected: "default", Current: null, Custom: null }, "a fresh start is not Default");
            int changes = 0, saved = 0;
            void Expect(string selected, ThemeFile? look, string what)
            {
                Require(styles.Selected == selected && general.Style == selected && styles.Current == look && applied[^1] == look, $"{what}: {styles.Selected} shows");
                Require(applied.Count == changes + 1 && saves == saved && analytics.Buffered == changes, $"{what}: applied {applied.Count - 1}, recorded {analytics.Buffered} of {changes}, saved {saves} of {saved}");
            }

            foreach (var id in BuiltIns)
            {
                styles.Select(id);
                (changes, saved) = (changes + 1, saved + 1);
                Expect(id, SurfaceStyles.BuiltIn(id), id);
                styles.Select(id);
                Expect(id, SurfaceStyles.BuiltIn(id), $"{id} again");
            }
            styles.Select("custom");
            styles.Select("neon");
            Expect("graphite", SurfaceStyles.BuiltIn("graphite"), "a style that does not exist");

            // A refused file with nothing imported before, then a valid one, then the same file again.
            Require(styles.Import(Fixture("invalid/color-top-red.qnotchtheme")) == new ThemeError(ThemeErrorCode.Color, "top") && styles.Custom is null && !File.Exists(custom), "a refused file was imported");
            var source = Fixture("valid/other-spelling.qnotchtheme");
            Require(styles.Import(source) is null, "a valid file was refused");
            var theme = ThemeFile.Load(source, out _)!;
            (changes, saved) = (changes + 1, saved + 1);
            Expect("custom", theme, "an import");
            Require(File.ReadAllText(custom) == theme.Write(), "the imported style is not saved in the canonical form");
            Require(styles.Import(custom) is null, "the saved file cannot be imported");
            changes++; // the selection is still "custom": applied and recorded, with nothing new in general.json
            Expect("custom", theme, "an import over the selected imported style");

            var bytes = File.ReadAllBytes(custom);
            foreach (var bad in new[] { "invalid/name-path.qnotchtheme", "invalid/size-8193.qnotchtheme", "missing.qnotchtheme" })
                Require(styles.Import(Fixture(bad)) is not null, $"{bad} was imported");
            using (new FileStream(custom, FileMode.Open, FileAccess.Read, FileShare.Read)) // held by another program: it cannot be replaced
                Require(styles.Import(Fixture("valid/darkest.qnotchtheme")) == new ThemeError(ThemeErrorCode.Save), "a failed write is not a save error");
            Expect("custom", theme, "after failed imports");
            Require(styles.Custom == theme && File.ReadAllBytes(custom).SequenceEqual(bytes) && Directory.GetFileSystemEntries(dir) is [var only] && only == custom, "a failed import changed the imported style or left a file behind");

            var export = Path.Combine(dir, "QNotch Lagoon.qnotchtheme");
            styles.Select("lagoon");
            (changes, saved) = (changes + 1, saved + 1);
            Expect("lagoon", SurfaceStyles.BuiltIn("lagoon"), "a built-in style after an imported one");
            Require(styles.Custom == theme, "choosing another style lost the imported one");
            Require(styles.Export(export) is null && File.ReadAllText(export) == SurfaceStyles.BuiltIn("lagoon").Write(), "the exported file is not the selected style");
            Require(styles.Export(Path.Combine(dir, "missing", "a.qnotchtheme")) == new ThemeError(ThemeErrorCode.Export), "a failed export has no error");
            Require(styles.Import(export) is null && styles.Custom == SurfaceStyles.BuiltIn("lagoon"), "an exported style cannot be imported");
            (changes, saved) = (changes + 1, saved + 1);
            Expect("custom", SurfaceStyles.BuiltIn("lagoon"), "an exported style, imported");
            styles.Select("default");
            (changes, saved) = (changes + 1, saved + 1);
            Expect("default", null, "Default");
            Require(general is { Theme: ThemeChoice.Light, AccentColor: "#B07CFF" } && styles.Custom is not null && File.Exists(custom), "a style changed Theme, the accent or the imported style");

            // One kind of event, with nothing about the style in it.
            analytics.FlushAsync().GetAwaiter().GetResult();
            var sent = transport.Bodies.SelectMany(b => JsonDocument.Parse(b).RootElement.GetProperty("batch").EnumerateArray()).Select(e => e.GetProperty("properties")).ToList();
            Require(sent.Count == changes && sent.All(p => p.GetProperty("module").GetString() == "settings" && p.GetProperty("action").GetString() == "change" && p.GetProperty("target").GetString() == "theme"
                && !p.TryGetProperty("enabled", out _)), "a change is not one settings/change/theme");
            Require(!transport.Bodies.Any(b => b.Contains('#') || BuiltIns.Append("custom").Any(id => b.Contains(id, StringComparison.OrdinalIgnoreCase))), "analytics name the style");

            // The next start. An unknown value and a missing or damaged file show Default, and nothing is deleted.
            string Start(string style) => new SurfaceStyles(new GeneralSettings { Style = style }, applied.Add, dir).Selected;
            Require(Start("custom") == "custom" && applied[^1] == SurfaceStyles.BuiltIn("lagoon") && Start("ember") == "ember" && applied[^1] == SurfaceStyles.BuiltIn("ember"), "the saved style is not there after a restart");
            foreach (var unknown in new[] { "neon", "", "Lagoon" }) Require(Start(unknown) == "default" && applied[^1] is null, $"\"{unknown}\" does not show Default");
            File.Copy(Fixture("invalid/truncated.qnotchtheme"), custom, overwrite: true);
            Require(Start("custom") == "default" && applied[^1] is null && File.Exists(custom), "a damaged imported style is shown or deleted");
            File.Delete(custom);
            Require(Start("custom") == "default" && applied[^1] is null, "a missing imported style is shown");

            var demo = new SurfaceStyles(new GeneralSettings(), applied.Add, dir, readOnly: true);
            Require(demo.Import(source) is null && demo.Selected == "custom" && !File.Exists(custom), "a diagnostics run wrote the imported style");
            // The user's imported style: every normal start has it, a diagnostics run only when it asked for it.
            File.Copy(source, custom);
            SurfaceStyles Open(string style, bool diagnostics) => new(new GeneralSettings { Style = style }, applied.Add, dir, diagnostics);
            Require(Open("default", false).Custom == theme && Open("lagoon", false).Custom == theme, "a normal start lost the imported style");
            Require(Open("default", true) is { Custom: null, Selected: "default" } && Open("lagoon", true) is { Custom: null, Selected: "lagoon" }, "a diagnostics run loaded the imported style without being asked");
            Require(Open("custom", true) is { Selected: "custom" } run && run.Custom == theme && applied[^1] == theme, "a diagnostics run cannot show the imported style");
        }
        finally { Analytics.Current = previous; }
    });

    /// <summary>general.json from before the setting or with a value it cannot have, and setup codes.</summary>
    public static void Storage()
    {
        static GeneralSettings Read(string json) => JsonSerializer.Deserialize<GeneralSettings>(json, SettingsStore.Json)!;
        foreach (var value in new[] { "", "\"Style\": 7,", "\"Style\": null,", "\"Style\": true,", "\"Style\": {\"a\": [1]},", "\"Style\": [\"lagoon\"],", "\"Style\": \"\\ud800\"," })
            Require(Read("{ \"HoverDwellMs\": 321, " + value + " \"ProfileName\": \"Alex\" }") is { Style: "default", HoverDwellMs: 321, ProfileName: "Alex" }, $"[{value}] lost the other settings");
        var json = JsonSerializer.Serialize(new GeneralSettings { Style = "ember" }, SettingsStore.Json);
        Require(json.Contains("\"Style\": \"ember\"") && Read(json).Style == "ember", "the style is not saved as its value");

        var sections = SetupCode.ShellSections;
        var from = new SettingsStore { ReadOnly = true };
        from.Save("general", new GeneralSettings { Style = "ember", Theme = ThemeChoice.Light, AccentColor = "#4CD98C" });
        foreach (var s in sections.Where(s => s.Id != "general")) from.Save(s.Id, Activator.CreateInstance(s.Shared.Type)!);
        var to = new SettingsStore { ReadOnly = true };
        to.Save("general", new GeneralSettings { Style = "orchid", Theme = ThemeChoice.Dark });
        foreach (var s in sections.Where(s => s.Id != "general")) to.Save(s.Id, Activator.CreateInstance(s.Shared.Type)!);
        Require(!SetupCode.All(ModuleList.All).Any(s => s.Shared.Fields.Contains("Style")), "a setup code has the style");
        var plan = SetupCode.Read(SetupCode.Export(from, sections), to, sections, out var error);
        Require(plan is not null, $"the setup code was refused: {error}");
        Require(Read(plan!.Files["general"]) is { Style: "orchid", Theme: ThemeChoice.Light, AccentColor: "#4CD98C" }, "a setup code changed the style, or not the theme and accent");
        Require(!plan.Files.Keys.Contains("custom"), "a setup code replaces the imported style");
    }

    /// <summary>The picker and the surfaces. Runs on the STA thread of an app with the theme loaded; its windows stay off-screen and are never activated.</summary>
    public static void Run()
    {
        try
        {
            InFolder(Page);
            InFolder(Picker);
            InFolder(Surfaces);
        }
        finally { ThemeManager.SetStyle(null); }
    }

    /// <summary>The Appearance page: Style first, then the rows only Default uses, in the user's own colors.</summary>
    static void Page(string dir)
    {
        var general = new GeneralSettings { Theme = ThemeChoice.Light, AccentColor = "#FF7CB0" };
        ThemeManager.Apply(general);
        var styles = new SurfaceStyles(general, ThemeManager.SetStyle, dir);
        var page = AppearanceSection.Create(general, new CardLayout(new Registry<CardDescriptor>(), general), styles);
        var host = Show(page, 700);
        string Rows() => string.Join(", ", Descendants(host).OfType<TextBlock>().Where(t => t.IsVisible && t.Text is "Style" or "Theme" or "Accent color" or "Reduce motion" or "Display name").Where(t => t.IsVisible).Select(t => t.Text));
        Require(Rows() == "Style, Theme, Accent color, Reduce motion, Display name", "the rows with Default: " + Rows());
        styles.Select("lagoon");
        Settle();
        Require(Rows() == "Style, Reduce motion, Display name", "the rows with a style: " + Rows());
        var outline = Outline.Of(page);
        var at = new[] { "\"Style\"", "#style-export", "#style-import", "#style-default", "#style-midnight", "#style-lagoon", "#style-ember", "#style-orchid", "#style-graphite" }.Select(p => outline.IndexOf(p, StringComparison.Ordinal)).ToList();
        Require(at[0] >= 0 && at.SequenceEqual(at.Order()), "the outline has another order:\n" + outline);
        Require(outline.Split('\n').Where(l => l.Contains("#style-")).Count(l => l.Contains("checked")) == 1 && outline.Split('\n').Single(l => l.Contains("#style-lagoon")).Contains("checked"), "the outline does not show the selected style");
        Require(Color((Brush)page.FindResource("AccentBrush")) == "#FF7CB0" && Color((Brush)page.FindResource("CardBrush")) == "#FFFFFF", "a style recolored the Settings window");
        styles.Select("default");
        Settle();
        Require(Rows() == "Style, Theme, Accent color, Reduce motion, Display name", "the rows did not come back: " + Rows());
        host.Close();
    }

    /// <summary>The picker's controls, with the file dialogs replaced.</summary>
    static void Picker(string dir)
    {
        var general = new GeneralSettings { Theme = ThemeChoice.Light, AccentColor = "#FF7CB0" };
        ThemeManager.Apply(general);
        var styles = new SurfaceStyles(general, ThemeManager.SetStyle, dir);
        string? open = null, save = null, suggested = null;
        var picker = new StylePicker(styles, () => open, name => { suggested = name; return save; });
        var host = Show(new StackPanel { Children = { picker } }, 700, focus: true);

        FrameworkElement? Part(string id) => Descendants(host).FirstOrDefault(e => AutomationProperties.GetAutomationId(e) == id && e.IsVisible);
        IEnumerable<RadioButton> Tiles() => Descendants(host).OfType<RadioButton>().Where(t => t.IsVisible);
        RadioButton Tile(string id) => (RadioButton)(Part("style-" + id) ?? throw new InvalidOperationException($"no tile {id}"));
        string Ids() => string.Join(" ", Descendants(host).Where(e => e.IsVisible).Select(AutomationProperties.GetAutomationId).Where(i => i.StartsWith("style-", StringComparison.Ordinal)).Select(i => i[6..]));
        void Press(string id) { Part(id)!.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Settle(); }
        string? Error() => (Part("style-error") as TextBlock)?.Text;
        static AutomationPeer Peer(FrameworkElement e) => UIElementAutomationPeer.CreatePeerForElement(e);
        static ISelectionItemProvider Item(RadioButton t) => (ISelectionItemProvider)Peer(t).GetPattern(PatternInterface.SelectionItem);

        const string BuiltInTiles = "default midnight lagoon ember orchid graphite";
        Require(Ids() == "import " + BuiltInTiles, "with Default: " + Ids());
        foreach (var id in BuiltInTiles.Split(' ').Reverse())
        {
            Item(Tile(id)).Select(); // as assistive technology does; the keyboard below clicks
            Settle();
            var tile = Tile(id);
            Require(styles.Selected == id && Tiles().Where(t => Item(t).IsSelected).SequenceEqual([tile]) && Ids() == (id == "default" ? "import " : "export import ") + BuiltInTiles, $"{id}: {styles.Selected} is selected, the page has {Ids()}");
            Require(Tiles().Where(t => t.IsTabStop).SequenceEqual([tile]), $"{id} is not the only tab stop");
            Require(Peer(tile).GetName() == L.T("settings.appearance.style." + id) && Peer(tile).GetAutomationControlType() == AutomationControlType.RadioButton, $"{id} is not a radio button with its name");
            var preview = Descendants(tile).OfType<Grid>().Single(g => g.Width == 72);
            var badge = Descendants(preview).OfType<Grid>().Single(g => g.Width == 14);
            Require(preview is { ActualWidth: 72, ActualHeight: 44 } && badge.IsVisible && Descendants(tile).OfType<TextBlock>().Single(t => t.Text == (string)tile.Tag).FontWeight == FontWeights.SemiBold, $"{id} is not drawn as the selected tile");
        }
        Require(Descendants(host).OfType<Grid>().Count(g => g.Width == 14 && g.IsVisible) == 1, "more than one tile has the check mark");
        var group = Peer((FrameworkElement)VisualTreeHelper.GetParent(Tile("default")));
        Require(group.GetName() == "Style" && group.GetAutomationControlType() == AutomationControlType.Group, "the tiles are not a group named Style");

        // Previews: each from its own values, Default from what the app looks like now.
        foreach (var id in BuiltIns)
        {
            var t = SurfaceStyles.BuiltIn(id);
            var borders = Descendants(Tile(id)).OfType<Border>().ToList();
            Require(borders.Any(b => b.Background is LinearGradientBrush g && g.GradientStops[0].Color == t.Top && g.GradientStops[1].Color == t.Bottom && g.Opacity == t.Opacity / 100.0 && Color(b.BorderBrush) == Hex(t.Border))
                && borders.Any(b => Color(b.Background) == Hex(t.Card) && Color(b.BorderBrush) == Hex(t.Border)) && borders.Any(b => b.Width == 22 && Color(b.Background) == Hex(t.Accent)), $"the preview of {id} has other colors");
        }
        bool Draws(string color) => Descendants(Tile("default")).OfType<Border>().Any(b => Color(b.Background) == color);
        Require(Draws("#F7F7FA") && Draws("#FF7CB0"), "Default's preview is not the light look with the accent");
        general.Theme = ThemeChoice.Dark;
        general.AccentColor = "#4CD98C";
        ThemeManager.Apply(general);
        Settle();
        Require(Draws("#0B0B0D") && Draws("#4CD98C"), "Default's preview did not follow the theme and accent");

        // The keyboard: the arrows move the focus, Space and Return select, and Tab goes in at the selected tile and out again.
        static FrameworkElement? Focused() => Keyboard.FocusedElement as FrameworkElement;
        void Type(params Key[] keys)
        {
            foreach (var key in keys)
            {
                var target = Focused()!;
                foreach (var routed in new[] { Keyboard.PreviewKeyDownEvent, Keyboard.KeyDownEvent, Keyboard.PreviewKeyUpEvent, Keyboard.KeyUpEvent })
                    target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key) { RoutedEvent = routed });
                Settle();
            }
        }
        static void Tab(bool back = false) => Focused()!.MoveFocus(new TraversalRequest(back ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next));
        void At(string id, string selected, string what) =>
            Require(Focused() is { } f && AutomationProperties.GetAutomationId(f) == "style-" + id && styles.Selected == selected, $"{what}: the focus is on {(Focused() is { } g ? AutomationProperties.GetAutomationId(g) : "nothing")} and {styles.Selected} is selected");
        styles.Select("lagoon");
        Settle();
        Tile("lagoon").Focus();
        At("lagoon", "lagoon", "Focus");
        Type(Key.Right, Key.Right);
        At("orchid", "lagoon", "Right twice");
        Type(Key.Space);
        At("orchid", "orchid", "Space");
        Type(Key.Left, Key.Return);
        At("ember", "ember", "Left and Return");
        Type(Key.Left, Key.Left, Key.Left, Key.Left, Key.Left);
        At("default", "ember", "Left past the first tile");
        Tab(back: true);
        At("import", "ember", "Shift+Tab from another tile");
        Tab();
        At("ember", "ember", "Tab into the tiles");
        Tab(back: true);
        Tab(back: true);
        At("export", "ember", "Shift+Tab twice");
        Tile("graphite").Focus();
        Tab(back: true);
        At("import", "ember", "Shift+Tab from a tile after the selected one");

        // Import and export: the suggested name, cancel, an error that goes away, and the imported tile.
        Press("style-export"); // cancel
        Require(suggested == "QNotch Ember.qnotchtheme" && Error() is null, $"Export suggests {suggested} and says {Error()}");
        save = Path.Combine(dir, "missing", "a.qnotchtheme");
        Press("style-export");
        Require(Error() == "Could not export this theme.", $"a failed export says {Error()}");
        Press("style-import"); // cancel
        Require(Error() is null && styles is { Selected: "ember", Custom: null }, "a canceled import changed something or kept the error");
        foreach (var (file, text) in new[]
        {
            ("missing.qnotchtheme", "Could not read this file."), ("invalid/size-8193.qnotchtheme", "This file is too large for a theme."), ("invalid/array.qnotchtheme", "This is not a QNotch theme."),
            ("invalid/version-2.qnotchtheme", "This theme needs a newer version of QNotch."), ("invalid/field-missing.qnotchtheme", "This theme has missing or unknown fields."),
            ("invalid/name-markup.qnotchtheme", "This theme's name has characters QNotch cannot use, or is too long."), ("invalid/opacity-84.qnotchtheme", "This theme's opacity must be a whole number from 85 to 100."),
            ("invalid/color-card-blue.qnotchtheme", "This theme has a color QNotch cannot use (card)."),
        })
        {
            open = Fixture(file);
            Press("style-import");
            Require(Error() == text && styles is { Selected: "ember", Custom: null }, $"{file} says {Error()}");
        }
        Require(AutomationProperties.GetLiveSetting(Part("style-error")!) == AutomationLiveSetting.Assertive, "the error is not announced");
        Press("style-ember");
        Require(Error() is null, "choosing a tile keeps the error");
        Press("style-import");
        picker.Visibility = Visibility.Collapsed;
        picker.Visibility = Visibility.Visible;
        Settle();
        Require(Error() is null, "leaving the page keeps the error");

        Part("style-import")!.Focus();
        open = Fixture("valid/brightest-opaque.qnotchtheme");
        Press("style-import");
        Require(Ids() == $"export import {BuiltInTiles} custom" && styles.Selected == "custom" && Item(Tile("custom")).IsSelected, "after an import: " + Ids());
        Require(Peer(Tile("custom")).GetName() == "Brightest allowed style1, custom" && Equals(Tile("custom").ToolTip, "Brightest allowed style1") && Tiles().Count(t => t.ToolTip is not null) == 1, "the imported tile has another name or tooltip");
        At("import", "custom", "after an import");
        open = Fixture("valid/brightest-translucent.qnotchtheme");
        Press("style-import");
        Require(Peer(Tile("custom")).GetName() == "A, custom" && Tile("custom").ToolTip is null && Descendants(Tile("custom")).OfType<Border>().Any(b => b.Background is LinearGradientBrush { Opacity: 0.85 }), "a second import does not replace the tile");
        host.Close();

        // A narrow page wraps the tiles and cuts none off.
        host = Show(new StackPanel { Children = { new StylePicker(styles) } }, 300);
        var places = Tiles().Select(t => t.TranslatePoint(new Point(), host)).ToList();
        Require(places.Count == 7 && places.All(p => p.X >= 0 && p.X + 72 <= 300) && places[^1].Y > places[0].Y + 44, "the tiles do not wrap");
        host.Close();
    }

    /// <summary>What a style recolors, what it leaves alone, and that Default brings the old colors back.</summary>
    static void Surfaces(string dir)
    {
        var general = new GeneralSettings { Theme = ThemeChoice.Light, AccentColor = "#7C83FF" };
        ThemeManager.Apply(general);
        var styles = new SurfaceStyles(general, ThemeManager.SetStyle, dir);
        var main = new NotchWindow { Offscreen = true };
        main.InitHandle();
        var card = new CardHost(new CardDescriptor("test", "Test", 10, () => new Border()), new CardLayout(new Registry<CardDescriptor>(), general)) { Width = 188, Height = 120 };
        main.TabHost.Children.Add(card);
        main.PanelLayer.Visibility = Visibility.Visible;
        main.Root.Measure(new Size(800, 500));
        main.Root.Arrange(new Rect(0, 0, 800, 500));
        var satellite = new Satellite(main, Monitors.Get(0), new Registry<SegmentDescriptor>(), new()) { Number = 2 };
        var settings = Show(new Border(), 100);

        static Dictionary<string, string> Look(FrameworkElement e) => Keys.ToDictionary(k => k, k => e.FindResource(k) is SolidColorBrush b ? b.Color.ToString() : "gradient");
        var app = Look(settings);
        Require(Look(main).SequenceEqual(app) && Look(satellite).SequenceEqual(app), "Default does not use the app's colors");
        foreach (var id in BuiltIns)
        {
            var t = SurfaceStyles.BuiltIn(id);
            styles.Select(id);
            Settle();
            foreach (var surface in new[] { main.Surface, main.Glance, satellite.Surface })
                Require(surface.Background is LinearGradientBrush { IsFrozen: true, StartPoint: { X: 0, Y: 0 }, EndPoint: { X: 0, Y: 1 } } g && g.GradientStops[0].Color == t.Top && g.GradientStops[1].Color == t.Bottom
                    && (g.Opacity == t.Opacity / 100.0 || g.Opacity == 1) && Color(surface.BorderBrush) == Hex(t.Border), $"{id}: a surface has other colors"); // 1: Transparency effects is off on this PC
            var body = Descendants(card).OfType<Border>().First();
            Require(Color(body.Background) == Hex(t.Card) && Color(body.BorderBrush) == Hex(t.Border), $"{id}: the card has other colors");
            foreach (var part in new FrameworkElement[] { main, card, satellite })
                Require(Color((Brush)part.FindResource("AccentBrush")) == Hex(t.Accent) && Color((Brush)part.FindResource("TextPrimaryBrush")) == "#F4F4F7", $"{id}: {part.GetType().Name} has another accent or text color");
            Require(ThemeManager.IsNotchDark && !ThemeManager.IsDark && Look(settings).SequenceEqual(app), $"{id} recolored a window it does not cover");
        }

        // Derived colors, worked out by hand from Lagoon: card #0C2A30, border #1D5556, accent #7FEBC9.
        styles.Select("lagoon");
        foreach (var (key, want) in new[] { ("CardHoverBrush", "#FF163338"), ("StrokeStrongBrush", "#FF38696A"), ("AccentHoverBrush", "#FF96EFD3"), ("AccentSoftBrush", "#387FEBC9"), ("OnAccentBrush", "#FF0B0B0D"), ("ToggleKnobOnBrush", "#FF0B0B0D"), ("SurfaceRaisedBrush", "#FF0C2A30") })
            Require(Look(main)[key] == want, $"{key} is {Look(main)[key]}, not {want}");

        // A menu and a tooltip take the style of what they open from, and give it back when they open from somewhere else.
        var menu = new ContextMenu();
        var tip = new ToolTip();
        void OpenFrom(UIElement from)
        {
            menu.PlacementTarget = tip.PlacementTarget = from;
            menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent)); // only the event: a real menu would take the mouse from the user
            tip.RaiseEvent(new RoutedEventArgs(ToolTip.OpenedEvent));
        }
        OpenFrom(card);
        Require(Look(menu).SequenceEqual(Look(main)) && Look(tip).SequenceEqual(Look(main)), "a menu or tooltip of the notch does not have the style");
        OpenFrom((UIElement)settings.Content);
        Require(Look(menu).SequenceEqual(app) && Look(tip).SequenceEqual(app), "a menu or tooltip of Settings has the style");
        OpenFrom(card);
        Pixels(main.Surface.Background);

        styles.Select("default");
        Settle();
        OpenFrom(card);
        foreach (var part in new FrameworkElement[] { main, card, satellite, menu, tip }) Require(Look(part).SequenceEqual(app), $"Default does not bring the colors of {part.GetType().Name} back");
        Require(Color(main.Surface.Background) == "#F7F7FA" && !ThemeManager.IsNotchDark && general is { Theme: ThemeChoice.Light, AccentColor: "#7C83FF" }, "Default is not the light look");

        // A window that opens while a style is on has it from the start.
        styles.Select("ember");
        var late = new NotchWindow { Offscreen = true };
        Require(Color((Brush)late.FindResource("CardBrush")) == Hex(SurfaceStyles.BuiltIn("ember").Card), "a new window has no style");
        late.Close();
        satellite.Close();
        settings.Close();
        main.Close();

        // The gradient runs over the whole height, at the style's opacity.
        static void Pixels(Brush background)
        {
            var t = SurfaceStyles.BuiltIn("lagoon");
            var sample = new Border { Background = background, Width = 40, Height = 200 };
            sample.Measure(new Size(40, 200));
            sample.Arrange(new Rect(0, 0, 40, 200));
            var picture = new RenderTargetBitmap(40, 200, 96, 96, PixelFormats.Pbgra32);
            picture.Render(sample);
            var alpha = background.Opacity;
            foreach (var y in new[] { 1, 60, 100, 140, 198 })
            {
                var px = new byte[4];
                picture.CopyPixels(new Int32Rect(20, y, 1, 1), px, 4, 0);
                double Of(byte a, byte b) => (a + (b - a) * (y + 0.5) / 200) * alpha;
                Require(Math.Abs(px[3] - 255 * alpha) <= 1 && Math.Abs(px[2] - Of(t.Top.R, t.Bottom.R)) <= 1.5 && Math.Abs(px[1] - Of(t.Top.G, t.Bottom.G)) <= 1.5 && Math.Abs(px[0] - Of(t.Top.B, t.Bottom.B)) <= 1.5,
                    $"row {y} of the background is {px[2]},{px[1]},{px[0]} at {px[3]}");
            }
        }
    }

    /// <param name="focus">Its controls can have the keyboard focus of this thread. Only a window in front is in front for the user: that stays theirs.</param>
    static Window Show(UIElement content, double width, bool focus = false)
    {
        var w = new Window { Content = content, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Left = -20000, Top = 0, Width = width, Height = 800, ShowInTaskbar = false, ShowActivated = false };
        var handle = new WindowInteropHelper(w).EnsureHandle();
        if (!focus) Native.SetWindowLongPtr(handle, Native.GWL_EXSTYLE, (nint)(Native.GetWindowLongPtr(handle, Native.GWL_EXSTYLE) | Native.WS_EX_NOACTIVATE));
        w.Show();
        Settle();
        return w;
    }

    static void InFolder(Action<string> run)
    {
        var dir = Directory.CreateTempSubdirectory("qnotch-themes-").FullName;
        try { run(dir); }
        finally { Directory.Delete(dir, recursive: true); }
    }

    sealed class Transport : HttpMessageHandler
    {
        public readonly List<string> Bodies = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(token));
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK);
        }
    }

    static string Code(ThemeErrorCode code) => code switch
    {
        ThemeErrorCode.TooLarge => "too-large", ThemeErrorCode.NotATheme => "not-a-theme", ThemeErrorCode.NewerVersion => "newer-version", _ => code.ToString().ToLowerInvariant(),
    };

    static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    static string? Color(Brush? b) => b is SolidColorBrush s ? Hex(s.Color) : null;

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
