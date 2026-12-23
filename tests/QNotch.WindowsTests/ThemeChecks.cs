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
internal static partial class ThemeChecks
{
    static readonly string[] BuiltIns = ["midnight", "lagoon", "ember", "orchid", "graphite", "frost"];
    /// <summary>The tile after Frost, where Windows can show it (LiquidStyleChecks).</summary>
    static readonly string[] LiquidTile = QNotch.Theme.Liquid.ScreenCapture.OsSupported ? ["liquid-glass"] : [];
    static readonly string[] Packs = ["pack-1", "pack-2", "pack-3", "pack-4", "pack-5", "pack-6", "pack-7", "pack-8"];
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
            var t = ThemeFile.Load(Fixture(file), out var error);
            Require(t is not null && error is null, $"{file}: {error}");
            Require(Matches(t!, c.GetProperty("theme")), $"{file} reads as {t}");
            RoundTrip(t!, file);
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

        Require(SurfaceStyles.Ids.SequenceEqual(["default", .. BuiltIns, "liquid-glass", .. Packs, "custom"]), "the saved values or their order changed");
        Require(Directory.GetFiles(Repository("themes"), "*.json").Select(Path.GetFileNameWithoutExtension).Order().SequenceEqual(BuiltIns.Order()), "themes/ and the built-in styles differ");
        foreach (var id in BuiltIns)
        {
            var theme = SurfaceStyles.BuiltIn(id);
            Require(theme.Name == L.T("settings.appearance.style." + id), $"{id} has the name {theme.Name}");
            Require(theme.Write() == File.ReadAllText(Repository($"themes/{id}.json")).Replace("\r\n", "\n"), $"{id} is not written in its canonical form");
            Require(theme.IsGlass == (id == "frost"), $"{id} is {(theme.IsGlass ? "" : "not ")}glass");
            RoundTrip(theme, id);
        }

        // Theme collections (spec/themes.md, Theme collection).
        using var packs = JsonDocument.Parse(File.ReadAllBytes(Fixture("packs/cases.json")));
        var packListed = new List<string>();
        foreach (var c in packs.RootElement.GetProperty("valid").EnumerateArray())
        {
            var file = c.GetProperty("file").GetString()!;
            packListed.Add(file);
            var loaded = ThemeCollection.Load(Fixture("packs/" + file), out var error);
            var themes = loaded?.Themes;
            var want = c.GetProperty("themes").EnumerateArray().ToList();
            Require(themes is not null && error is null && themes.Count == want.Count && themes.Zip(want).All(p => Matches(p.First, p.Second)), $"packs/{file}: {error}");
            var written = ThemeCollection.Write(themes!);
            Require(ThemeCollection.Read(Encoding.UTF8.GetBytes(written), out _) is { } again && again.Themes.SequenceEqual(themes!), $"packs/{file} changes when it is written and read again");
            Require(Encoding.UTF8.GetString(loaded!.Installed.Span) == written, $"packs/{file} is not installed in its canonical form");
        }
        Require(ThemeCollection.Write(ThemeCollection.Load(Fixture("packs/valid/one.qnotchpack"), out _)!.Themes) is var one && Encoding.UTF8.GetBytes(one).SequenceEqual(File.ReadAllBytes(Fixture("packs/valid/one.qnotchpack"))),
            "packs/valid/one.qnotchpack is not written as its own bytes");
        foreach (var c in packs.RootElement.GetProperty("invalid").EnumerateArray())
        {
            var file = c.GetProperty("file").GetString()!;
            packListed.Add(file);
            Require(ThemeCollection.Load(Fixture("packs/" + file), out var error) is null && error is not null && Code(error.Code) == c.GetProperty("error").GetString() && error.Field is null, $"packs/{file}: {error}");
        }
        var packFiles = new[] { "valid", "invalid" }.SelectMany(d => Directory.GetFiles(Fixture("packs/" + d)).Select(f => d + "/" + Path.GetFileName(f)));
        Require(packFiles.Order(StringComparer.Ordinal).SequenceEqual(packListed.Order(StringComparer.Ordinal)), "a collection fixture is not in packs/cases.json, or is listed twice");
        Require(ThemeCollection.Load(Fixture("packs/missing.qnotchpack"), out var unread) is null && unread == new ThemeError(ThemeErrorCode.Read), "a missing collection is not a read error");
        Require(ThemeCollection.IsCollection("a.QNotchPACK") && !ThemeCollection.IsCollection("a.qnotchtheme") && !ThemeCollection.IsCollection("a.qnotchpac\u212A"),
            "a collection is not told by its extension, ignoring ASCII case only");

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
            int changes = 0, saved = 0, imports = 0;
            void Expect(string selected, ThemeFile? look, string what)
            {
                Require(styles.Selected == selected && styles.Shown == selected && general.Style == selected && styles.Current == look && applied[^1] == look, $"{what}: {styles.Selected} shows");
                Require(applied.Count == changes + 1 && saves == saved && analytics.Buffered == changes + imports, $"{what}: applied {applied.Count - 1}, recorded {analytics.Buffered} of {changes + imports}, saved {saves} of {saved}");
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
            Expect(BuiltIns[^1], SurfaceStyles.BuiltIn(BuiltIns[^1]), "a style that does not exist");

            // A refused file with nothing imported before, then a valid one, then the same file again.
            Require(styles.Import(Fixture("invalid/color-top-red.qnotchtheme")) == new ThemeError(ThemeErrorCode.Color, "top") && styles.Custom is null && !File.Exists(custom), "a refused file was imported");
            var source = Fixture("valid/other-spelling.qnotchtheme");
            Require(styles.Import(source) is null, "a valid file was refused");
            var theme = ThemeFile.Load(source, out _)!;
            (changes, saved, imports) = (changes + 1, saved + 1, imports + 1);
            Expect("custom", theme, "an import");
            Require(File.ReadAllText(custom) == theme.Write(), "the imported style is not saved in the canonical form");
            Require(styles.Import(custom) is null, "the saved file cannot be imported");
            (changes, imports) = (changes + 1, imports + 1); // the selection is still "custom": applied and recorded, with nothing new in general.json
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
            (changes, saved, imports) = (changes + 1, saved + 1, imports + 1);
            Expect("custom", SurfaceStyles.BuiltIn("lagoon"), "an exported style, imported");
            styles.Select("default");
            (changes, saved) = (changes + 1, saved + 1);
            Expect("default", null, "Default");
            Require(general is { Theme: ThemeChoice.Light, AccentColor: "#B07CFF" } && styles.Custom is not null && File.Exists(custom), "a style changed Theme, the accent or the imported style");

            // A change, and an import just before its change, with nothing about the style in them.
            analytics.FlushAsync().GetAwaiter().GetResult();
            var sent = transport.Bodies.SelectMany(b => JsonDocument.Parse(b).RootElement.GetProperty("batch").EnumerateArray()).Select(e => e.GetProperty("properties")).ToList();
            var kinds = sent.Select(p => $"{p.GetProperty("module").GetString()}/{p.GetProperty("action").GetString()}/{p.GetProperty("target").GetString()}").ToList();
            Require(sent.Count == changes + imports && kinds.Count(k => k == "settings/change/style") == changes && kinds.Count(k => k == "settings/import_style/theme_file") == imports
                && kinds.Select((k, i) => !k.StartsWith("settings/import_style/", StringComparison.Ordinal) || kinds.ElementAtOrDefault(i + 1) == "settings/change/style").All(ok => ok)
                && sent.All(p => !p.TryGetProperty("enabled", out _)), "a change is not one settings/change/style, or an import not one settings/import_style/theme_file before it");
            Require(!transport.Bodies.Any(b => b.Contains('#') || BuiltIns.Append("custom").Any(id => b.Contains(id, StringComparison.OrdinalIgnoreCase))), "analytics name the style");

            // The next start. An unknown value and a missing or damaged file show Default, and nothing is deleted.
            string Start(string style)
            {
                var started = new SurfaceStyles(new GeneralSettings { Style = style }, applied.Add, dir);
                Require(started.Shown == started.Selected, $"a start with {style} reports {started.Shown} and shows {started.Selected}");
                return started.Selected;
            }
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

    /// <summary>Theme collections: an import installs them and selects the first, leaves Custom alone, a failure changes nothing, each place exports
    /// as an ordinary glass theme, and the next start and a diagnostics run read what they should.</summary>
    public static void Collections() => InFolder(dir =>
    {
        string custom = Path.Combine(dir, "custom.qnotchtheme"), pack = Path.Combine(dir, "collection.qnotchpack");
        var general = new GeneralSettings();
        var applied = new List<ThemeFile?>();
        var transport = new Transport();
        using var analytics = new Analytics("phc_test", new Uri("https://example.invalid/batch/"), () => true, () => ("distinct", "install", "anonymous"), new HttpClient(transport), false);
        var previous = Analytics.Current;
        Analytics.Current = analytics;
        try
        {
            var styles = new SurfaceStyles(general, applied.Add, dir);
            var changed = new List<string?>();
            styles.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
            Require(styles.Import(Fixture("valid/glass.qnotchtheme")) is null && styles is { Selected: "custom", Current.IsGlass: true }, "a glass theme file is not imported as Custom");
            var customBytes = File.ReadAllBytes(custom);
            Require(Encoding.UTF8.GetString(customBytes) == styles.Custom!.Write() && styles.Custom.Write().Contains("\"version\": 2,"), "an imported glass theme is not saved as version 2");

            var eight = ThemeCollection.Load(Fixture("packs/valid/eight.qnotchpack"), out _)!.Themes;
            var recorded = analytics.Buffered;
            Require(styles.Import(Fixture("packs/valid/eight.qnotchpack")) is null, "a valid collection was refused");
            Require(styles.Selected == "pack-1" && styles.Shown == "pack-1" && general.Style == "pack-1" && styles.Current == eight[0] && applied[^1] == eight[0] && styles.Collection!.SequenceEqual(eight), "a collection import does not select its first theme");
            Require(styles.Custom is not null && File.ReadAllBytes(custom).SequenceEqual(customBytes), "a collection import changed the Custom style");
            Require(File.ReadAllText(pack) == ThemeCollection.Write(eight) && !File.ReadAllBytes(pack).AsSpan().StartsWith(Encoding.UTF8.Preamble), "the installed collection is not in its canonical form");
            Require(analytics.Buffered == recorded + 2 && changed.Contains(nameof(SurfaceStyles.Collection)), "a collection import is not one import and one change");
            // Every place selects; a place beyond the collection does not.
            for (var n = 0; n < Packs.Length; n++)
            {
                styles.Select(Packs[n]);
                Require(styles.Selected == Packs[n] && applied[^1] == eight[n], $"{Packs[n]} does not show its theme");
            }
            Require(styles.Import(Fixture("packs/valid/one.qnotchpack")) is null && styles.Selected == "pack-1" && styles.Collection is [{ Name: "Ice" }], "a second collection does not replace the first");
            recorded = analytics.Buffered;
            Require(styles.Import(Fixture("packs/valid/one.qnotchpack")) is null && analytics.Buffered == recorded + 2, "a collection import over a selected collection theme is not an import and a change");
            styles.Select("pack-2");
            Require(styles.Selected == "pack-1", "an empty place was selected");

            // Failures change nothing: not the selection, the look or either file.
            var packBytes = File.ReadAllBytes(pack);
            var look = applied.Count;
            foreach (var (file, code) in new[] { ("packs/invalid/invalid-entry.qnotchpack", ThemeErrorCode.Collection), ("packs/invalid/size-65537.qnotchpack", ThemeErrorCode.TooLarge), ("packs/missing.qnotchpack", ThemeErrorCode.Read),
                ("packs/invalid/v1-entry.qnotchpack", ThemeErrorCode.Collection) })
                Require(styles.Import(Fixture(file)) == new ThemeError(code), $"{file} gives another error");
            using (new FileStream(pack, FileMode.Open, FileAccess.Read, FileShare.Read)) // held by another program: it cannot be replaced
                Require(styles.Import(Fixture("packs/valid/eight.qnotchpack")) == new ThemeError(ThemeErrorCode.Save), "a failed write is not a save error");
            Require(styles.Selected == "pack-1" && applied.Count == look && styles.Collection is [{ Name: "Ice" }] && File.ReadAllBytes(pack).SequenceEqual(packBytes) && File.ReadAllBytes(custom).SequenceEqual(customBytes)
                && Directory.GetFileSystemEntries(dir).Order().SequenceEqual(new[] { custom, pack }.Order()), "a failed collection import changed something or left a file behind");

            // A collection theme exports on its own as an ordinary glass theme file, which imports as Custom.
            var export = Path.Combine(dir, "QNotch Ice.qnotchtheme");
            Require(styles.Export(export) is null && File.ReadAllText(export) == styles.Collection![0].Write() && File.ReadAllText(export).Contains("\"version\": 2,") && !File.ReadAllText(export).Contains("themes"),
                "a collection theme does not export as a version 2 theme file");
            Require(styles.Import(export) is null && styles.Selected == "custom" && styles.Custom == styles.Collection![0] && styles.Collection.Count == 1, "an exported collection theme does not import as Custom");
            File.Delete(export);

            // The next start, and a diagnostics run, which reads the collection only when asked for one of its places.
            string Start(string style, bool diagnostics = false) => new SurfaceStyles(new GeneralSettings { Style = style }, applied.Add, dir, diagnostics).Selected;
            Require(Start("pack-1") == "pack-1" && applied[^1]!.Name == "Ice" && Start("pack-2") == "default" && applied[^1] is null && Start("pack-9") == "default", "a collection place after a restart");
            Require(new SurfaceStyles(new GeneralSettings(), applied.Add, dir, readOnly: true).Collection is null && Start("pack-1", diagnostics: true) == "pack-1", "a diagnostics run read the collection without being asked, or not when asked");
            var demo = new SurfaceStyles(new GeneralSettings(), applied.Add, dir, readOnly: true);
            Require(demo.Import(Fixture("packs/valid/eight.qnotchpack")) is null && demo.Selected == "pack-1" && File.ReadAllBytes(pack).SequenceEqual(packBytes), "a diagnostics run wrote the collection");
            File.Copy(Fixture("packs/invalid/duplicate-names.qnotchpack"), pack, overwrite: true);
            Require(Start("pack-1") == "default" && File.Exists(pack), "a damaged collection is shown or deleted");
            File.Delete(pack);
            Require(Start("pack-1") == "default" && Start("custom") == "custom", "a missing collection is shown, or took Custom with it");

            analytics.FlushAsync().GetAwaiter().GetResult();
            // Each import says which kind of file it was: the glass file, three collections, the exported theme, the diagnostics run's collection.
            var imported = transport.Bodies.SelectMany(b => JsonDocument.Parse(b).RootElement.GetProperty("batch").EnumerateArray()).Select(e => e.GetProperty("properties"))
                .Where(p => p.GetProperty("action").GetString() == "import_style").Select(p => p.GetProperty("target").GetString()).ToList();
            Require(imported.SequenceEqual(["theme_file", "theme_collection", "theme_collection", "theme_collection", "theme_file", "theme_collection"]), $"the imports recorded {string.Join(", ", imported)}");
            Require(!transport.Bodies.Any(b => b.Contains('#') || b.Contains("pack", StringComparison.OrdinalIgnoreCase) || b.Contains("Ice", StringComparison.Ordinal) || b.Contains("glass", StringComparison.OrdinalIgnoreCase)),
                "analytics name the collection or its themes");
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
        Require(!plan.Files.Keys.Contains("custom") && !plan.Files.Keys.Any(k => k.Contains("collection", StringComparison.OrdinalIgnoreCase) || k.Contains("pack", StringComparison.OrdinalIgnoreCase)),
            "a setup code replaces the imported style or the collection");
    }

    /// <summary>The picker and the surfaces. Runs on the STA thread of an app with the theme loaded; its windows stay off-screen and are never activated.</summary>
    public static void Run()
    {
        try
        {
            InFolder(Page);
            InFolder(Picker);
            InFolder(Surfaces);
            InFolder(Pictures);
            ReadableLight();
            Reflection();
        }
        finally { ThemeManager.SetStyle(null); }
    }

    /// <summary>The Appearance page: Style first, then the rows only Default uses, in the user's own colors.</summary>
    static void Page(string dir)
    {
        var general = new GeneralSettings { Theme = ThemeChoice.Light, AccentColor = "#FF7CB0" };
        ThemeManager.Apply(general);
        var styles = new SurfaceStyles(general, ThemeManager.SetStyle, dir);
        var page = AppearanceSection.Create(general, new CardLayout(new Registry<CardDescriptor>(), general), styles, new PetChoice(general, styles));
        var host = Show(page, 700);
        string Rows() => string.Join(", ", Descendants(host).OfType<TextBlock>().Where(t => t.IsVisible && t.Text is "Style" or "Theme" or "Accent color" or "Pet" or "Reduce motion" or "Display name").Where(t => t.IsVisible).Select(t => t.Text));
        Require(Rows() == "Style, Theme, Accent color, Pet, Reduce motion, Display name", "the rows with Default: " + Rows());
        styles.Select("lagoon");
        Settle();
        Require(Rows() == "Style, Pet, Reduce motion, Display name", "the rows with a style: " + Rows());
        var outline = Outline.Of(page);
        var at = ((string[])["\"Style\"", "#style-export", "#style-import", "#style-default", "#style-midnight", "#style-lagoon", "#style-ember", "#style-orchid", "#style-graphite", "#style-frost", .. LiquidTile.Select(id => "#style-" + id)]).Select(p => outline.IndexOf(p, StringComparison.Ordinal)).ToList();
        Require(at[0] >= 0 && at.SequenceEqual(at.Order()), "the outline has another order:\n" + outline);
        Require(outline.Split('\n').Where(l => l.Contains("#style-")).Count(l => l.Contains("checked")) == 1 && outline.Split('\n').Single(l => l.Contains("#style-lagoon")).Contains("checked"), "the outline does not show the selected style");
        Require(Color((Brush)page.FindResource("AccentBrush")) == "#FF7CB0" && Color((Brush)page.FindResource("CardBrush")) == "#FFFFFF", "a style recolored the Settings window");
        styles.Select("default");
        Settle();
        Require(Rows() == "Style, Theme, Accent color, Pet, Reduce motion, Display name", "the rows did not come back: " + Rows());

        // Theme and Accent color record a change only when the value changes: clicking the selected one records nothing.
        var transport = new Transport();
        using var analytics = new Analytics("phc_test", new Uri("https://example.invalid/batch/"), () => true, () => ("distinct", "install", "anonymous"), new HttpClient(transport), false);
        var previous = Analytics.Current;
        Analytics.Current = analytics;
        try
        {
            var click = typeof(ButtonBase).GetMethod("OnClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            void Click(RadioButton b) { click.Invoke(b, null); Settle(); } // a real click: RadioButton checks itself, then raises Click
            var modes = Descendants(host).OfType<RadioButton>().Where(r => r.GroupName == "theme").ToList();
            Click(modes.Single(r => r.IsChecked == true));
            Require(analytics.Buffered == 0 && general.Theme == ThemeChoice.Light, "clicking the selected Theme recorded a change");
            Click(modes.Single(r => (string)r.Content == L.T("settings.appearance.dark")));
            Require(analytics.Buffered == 1 && general.Theme == ThemeChoice.Dark, "choosing another Theme is not one change");

            var swatches = Descendants(host).OfType<Border>().Where(b => b.Width == 26 && b.ToolTip is string s && s.StartsWith('#')).ToList();
            void Pick(string hex) { swatches.Single(b => (string)b.ToolTip == hex).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent }); Settle(); }
            Require(swatches.Count == 8, $"{swatches.Count} accent swatches");
            Pick("#FF7CB0");
            Require(analytics.Buffered == 1 && general.AccentColor == "#FF7CB0", "clicking the selected accent recorded a change");
            Pick("#4CD98C");
            Require(analytics.Buffered == 2 && general.AccentColor == "#4CD98C", "choosing another accent is not one change");
            analytics.FlushAsync().GetAwaiter().GetResult();
            var targets = transport.Bodies.SelectMany(b => JsonDocument.Parse(b).RootElement.GetProperty("batch").EnumerateArray()).Select(e => e.GetProperty("properties").GetProperty("target").GetString()).ToList();
            Require(targets.SequenceEqual(["theme", "accent"]), "recorded " + string.Join(", ", targets));
        }
        finally { Analytics.Current = previous; }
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

        var BuiltInTiles = string.Join(' ', ["default", .. BuiltIns, .. LiquidTile]);
        Require(Ids() == "import " + BuiltInTiles, "with Default: " + Ids());
        foreach (var id in BuiltIns.Prepend("default").Reverse()) // Liquid Glass: LiquidStyleChecks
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
            // Glass: the outline is the rim and the card is set into it.
            bool Outline(Brush? b) => t.Glass is { } g ? IsRim(b, g) : Color(b) == Hex(t.Border);
            bool CardOutline(Brush? b) => t.IsGlass ? IsInset(b, t) : Color(b) == Hex(t.Border);
            Require(borders.Any(b => b.Background is LinearGradientBrush g && g.GradientStops[0].Color == t.Top && g.GradientStops[1].Color == t.Bottom && g.Opacity == t.Opacity / 100.0 && Outline(b.BorderBrush))
                && borders.Any(b => Color(b.Background) == Hex(t.Card) && CardOutline(b.BorderBrush)) && borders.Any(b => b.Width == 22 && Color(b.Background) == Hex(Accent(t))), $"the preview of {id} has other colors");
            // Glass: the panel's reflection, catchlights and lower bevel at the preview's size.
            var sheens = Descendants(Tile(id)).OfType<GlassSheen>().ToList();
            Require(t.Glass is { } finish ? sheens is [{ Edges: true, Collapsed: 0, Closed: true, TopRadius: 8, BottomRadius: 8 } s] && s.Finish == finish : sheens.All(s => s.Finish is null), $"the preview of {id} has {(t.IsGlass ? "no" : "a")} reflection");
            if (t.IsGlass) Edged((Border)VisualTreeHelper.GetParent(sheens[0]), sheens[0], $"the preview of {id}");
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
            ("invalid/version-3.qnotchtheme", "This theme needs a newer version of QNotch."), ("invalid/field-missing.qnotchtheme", "This theme has missing or unknown fields."),
            ("invalid/name-markup.qnotchtheme", "This theme's name has characters QNotch cannot use, or is too long."), ("invalid/opacity-84.qnotchtheme", "This theme's opacity must be a whole number from 85 to 100."),
            ("invalid/color-card-blue.qnotchtheme", "This theme has a color QNotch cannot use (card)."),
            ("invalid/glass-material-other.qnotchtheme", "This theme's material is not one QNotch can use."), ("invalid/glass-sheen-101.qnotchtheme", "This theme's sheen must be a whole number from 0 to 100."),
            ("invalid/glass-rim-alpha.qnotchtheme", "This theme has a color QNotch cannot use (rimEnd)."), ("packs/invalid/nine.qnotchpack", "QNotch cannot use this theme collection."),
            ("packs/invalid/size-65537.qnotchpack", "This file is too large for a theme."), ("packs/missing.qnotchpack", "Could not read this file."),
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
        Require(Peer(Tile("custom")).GetName() == "Brightest allowed style1, custom" && Equals(Tile("custom").ToolTip, "Brightest allowed style1") && Tiles().Count(t => t.ToolTip is string) == 1, "the imported tile has another name or tooltip");
        At("import", "custom", "after an import");
        open = Fixture("valid/brightest-translucent.qnotchtheme");
        Press("style-import");
        Require(Peer(Tile("custom")).GetName() == "A, custom" && Tile("custom").ToolTip is null && Descendants(Tile("custom")).OfType<Border>().Any(b => b.Background is LinearGradientBrush { Opacity: 0.85 }), "a second import does not replace the tile");

        // A collection: its tiles come between the built-in ones and Custom, named after its themes, and the first is selected. Custom stays.
        Part("style-import")!.Focus();
        open = Fixture("packs/valid/eight.qnotchpack");
        Press("style-import");
        var eight = styles.Collection!;
        Require(Ids() == $"export import {BuiltInTiles} {string.Join(' ', Packs)} custom" && styles.Selected == "pack-1" && Item(Tile("pack-1")).IsSelected && Error() is null, "after a collection import: " + Ids());
        for (var n = 0; n < Packs.Length; n++)
        {
            var tile = Tile(Packs[n]);
            Require(Peer(tile).GetName() == eight[n].Name + ", custom" && (string)tile.Tag == eight[n].Name && Descendants(tile).OfType<TextBlock>().Any(t => t.Text == eight[n].Name), $"{Packs[n]} has another name");
            Require(Descendants(tile).OfType<Border>().Any(b => IsRim(b.BorderBrush, eight[n].Glass!)), $"{Packs[n]} is not drawn as glass");
        }
        Require(Equals(Tile("pack-8").ToolTip, "Arctic Night 24 Chars xx") && Tile("pack-1").ToolTip is null, "a long collection name has no tooltip, or a short one has");
        Tile("frost").Focus();
        foreach (var id in LiquidTile) { Type(Key.Right); At(id, "pack-1", "Right from Frost"); }
        Type(Key.Right);
        At("pack-1", "pack-1", "Right from the last built-in tile");
        Type(Key.Right, Key.Right, Key.Space);
        At("pack-3", "pack-3", "Space on a collection tile");
        Tile("pack-8").Focus();
        Type(Key.Right);
        At("custom", "pack-3", "Right from the last collection tile");
        open = Fixture("packs/valid/one.qnotchpack");
        Press("style-import");
        Require(Ids() == $"export import {BuiltInTiles} pack-1 custom" && styles.Selected == "pack-1" && Peer(Tile("pack-1")).GetName() == "Ice, custom", "a smaller collection does not hide the places it has no theme for: " + Ids());
        open = Fixture("packs/invalid/duplicate-names.qnotchpack");
        Press("style-import");
        Require(Error() == "QNotch cannot use this theme collection." && Ids() == $"export import {BuiltInTiles} pack-1 custom" + " error", "a refused collection changed the tiles: " + Ids());
        host.Close();

        // A narrow page wraps the tiles and cuts none off.
        host = Show(new StackPanel { Children = { new StylePicker(styles) } }, 300);
        var places = Tiles().Select(t => t.TranslatePoint(new Point(), host)).ToList();
        Require(places.Count == 9 + LiquidTile.Length && places.All(p => p.X >= 0 && p.X + 72 <= 300) && places[^1].Y > places[0].Y + 44, "the tiles do not wrap");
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
        var satellite = new Satellite(main, Monitors.Get(0), new Registry<SegmentDescriptor>(), new(), new PetState(new PillStates(new(), new(), main.Dispatcher))) { Number = 2 };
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
                    && (g.Opacity == t.Opacity / 100.0 || g.Opacity == 1) && (t.Glass is { } rim ? IsRim(surface.BorderBrush, rim) : Color(surface.BorderBrush) == Hex(t.Border)), $"{id}: a surface has other colors"); // 1: Transparency effects is off on this PC
            var body = Descendants(card).OfType<Border>().First();
            Require(Color(body.Background) == Hex(t.Card) && (t.IsGlass ? IsInset(body.BorderBrush, t) : Color(body.BorderBrush) == Hex(t.Border)), $"{id}: the card has other colors");
            Require((main.GlassLight.Finish is not null) == t.IsGlass, $"{id}: the glass light is {(t.IsGlass ? "off" : "on")}");
            foreach (var sheen in new[] { main.GlassSheen, main.GlanceGlassSheen, satellite.GlassSheen })
                Require(sheen.Finish == t.Glass, $"{id}: the reflection is {(t.IsGlass ? "off" : "on")}");
            foreach (var part in new FrameworkElement[] { main, card, satellite })
                Require(Color((Brush)part.FindResource("AccentBrush")) == Hex(Accent(t)) && Color((Brush)part.FindResource("TextPrimaryBrush")) == "#F4F4F7"
                    && Color((Brush)part.FindResource("TextSecondaryBrush")) == (t.IsGlass ? "#BFC1D0" : "#A1A1AD") && Color((Brush)part.FindResource("TextTertiaryBrush")) == (t.IsGlass ? "#9B9BAD" : "#6F6F7B"),
                    $"{id}: {part.GetType().Name} has another accent or text color");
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
        Require(new[] { main.GlassSheen, main.GlanceGlassSheen, satellite.GlassSheen }.All(s => s.Finish is null && Drawn(s) == 0), "Default draws a reflection");

        Glass(main, satellite, card, styles);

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

    /// <summary>Frost on the surfaces (spec/themes.md, Glass): the rim, inset cards, the glow only in the open panel, the pointer light, and the fallbacks
    /// for reduced motion, reduced transparency and a contrast theme.</summary>
    static void Glass(NotchWindow main, Satellite satellite, FrameworkElement card, SurfaceStyles styles)
    {
        var frost = SurfaceStyles.BuiltIn("frost");
        var g = frost.Glass!;
        var body = Descendants(card).OfType<Border>().First();
        try
        {
            ThemeManager.TransparencyOffOverride = false;
            ThemeManager.ContrastOverride = false;
            styles.Select("frost");
            Settle();
            // By hand from Frost: border #5A6074, rimEnd #5D6B82; mix(border, #000000, 0.4) and mix(border, rimEnd, 0.2).
            Require(body.BorderBrush is LinearGradientBrush inset && Hex(inset.GradientStops[0].Color) == "#363A46" && Hex(inset.GradientStops[1].Color) == "#5B6277", "Frost's inset outline has other colors");
            Require(main.Surface.Background.Opacity == 0.96 && IsRim(main.Surface.BorderBrush, g) && IsRim(satellite.Surface.BorderBrush, g) && main.GlassLight.Finish == g, "Frost is not drawn as glass");
            Require(Color((Brush)main.FindResource("CardBrush")) == Hex(frost.Card) && Color((Brush)main.FindResource("StrokeStrongBrush")) is not null, "Frost's cards are not opaque");

            // Collapsed: the reflection lighter than on the panel, the catchlights and the bevel, and no glow.
            Require(!main.GlassLight.IsVisible && main.GlassLight.Visibility == Visibility.Collapsed, "the collapsed pill has a glow");
            Require(main.GlassSheen is { Collapsed: 1, Reflect: 1 } && satellite.GlassSheen is { Collapsed: 1, Reflect: 1 } && main.GlanceGlassSheen.Collapsed == 1, "the collapsed pill or a satellite has the panel's reflection");
            main.Root.UpdateLayout();
            Lit(main.Surface, main.GlassSheen, "the collapsed pill");
            Snap(main.Surface, "frost-pill.png");
            main.CoverPanel(true);
            Require(main.GlassSheen.Reflect == 0, "the drop screen has a reflection under it");
            main.CoverPanel(false);
            Require(main.GlassSheen.Reflect == 1, "the reflection did not come back after the drop screen");
            main.SetOpen(true, animate: false);
            main.Root.InvalidateMeasure(); // the window is never shown: lay it out by hand
            main.Root.InvalidateArrange();
            main.Root.Measure(new Size(800, 500));
            main.Root.Arrange(new Rect(0, 0, 800, 500));
            main.Root.UpdateLayout();
            Require(main.GlassLight.Visibility == Visibility.Visible && main.GlassLight.Opacity == 1 && main.GlassLight.Radius == NotchWindow.PanelR, "the open panel has no glow");
            Require(main.GlassSheen is { Collapsed: 0, Reflect: 1 } && main.GlassSheen.BottomRadius == NotchWindow.PanelR, "the open panel does not have the panel's reflection");
            Lit(main.Surface, main.GlassSheen, "the open panel");
            var (glowed, plain) = Edge(main, 1, 12);
            Require(glowed > plain + 2, $"no glow inside the rim: {glowed} against {plain} on a {main.Surface.ActualWidth}x{main.Surface.ActualHeight} surface");

            // The pointer light: follows the pointer within a frame, and is gone at once when it leaves.
            Motion.Refresh(false);
            Snap(main.Surface, "frost-open.png");
            if (Motion.Enabled) // Windows' own animation setting may be off on this PC
            {
                var rim = Luma(Render(main.Surface), 0, 40);
                var lit = Light(main, new Point(0, 40));
                var away = Luma(Render(main.Surface), 0, 300); // more than 96 below the pointer: the rim as it was
                Require(main.GlassLight.Lit && main.GlassLight.LightCenter == new Point(0, 40) && lit > rim + 8, $"the rim does not light up near the pointer: {lit} against {rim}");
                Snap(main.Surface, "frost-open-pointer.png");
                main.GlassLight.Point(null);
                Pump();
                Require(Math.Abs(Luma(Render(main.Surface), 0, 300) - away) < 1 && Math.Abs(Luma(Render(main.Surface), 0, 40) - rim) < 1, "the pointer light reaches past 96, or stays");
                main.GlassLight.Point(null);
                Require(!main.GlassLight.Lit, "the pointer light stays after the pointer left");
                Motion.Refresh(true);
                main.GlassLight.Point(new Point(0, 40));
                Pump();
                Require(!main.GlassLight.Lit, "reduced motion has a pointer light");
                Motion.Refresh(false);
                Light(main, new Point(0, 40));
                Motion.Refresh(true);
                Require(!main.GlassLight.Lit, "turning on reduced motion leaves the pointer light on");
                Motion.Refresh(false);
            }

            // Reduced transparency: the tint at 100; rim, glow and inset cards stay.
            ThemeManager.TransparencyOffOverride = true;
            ThemeManager.RefreshTransparency();
            Settle();
            Require(main.Surface.Background.Opacity == 1 && IsRim(main.Surface.BorderBrush, g) && main.GlassLight.Finish == g && main.GlassSheen.Finish == g && IsInset(body.BorderBrush, frost), "reduced transparency lost the glass light or kept the see-through tint");

            // A contrast theme: the version 1 values at opacity 100, outlined in the strong border, and no glow or pointer light.
            ThemeManager.TransparencyOffOverride = false;
            ThemeManager.ContrastOverride = true;
            ThemeManager.RefreshTransparency();
            Settle();
            var strong = ThemeManager.Mix(frost.Border, Colors.White, 0.12);
            Require(main.Surface.Background.Opacity == 1 && Color(main.Surface.BorderBrush) == Hex(strong) && Color(satellite.Surface.BorderBrush) == Hex(strong) && Color(body.BorderBrush) == Hex(frost.Border)
                && main.GlassLight.Finish is null, "a contrast theme still draws the glass");
            Require(new[] { main.GlassSheen, main.GlanceGlassSheen, satellite.GlassSheen }.All(s => s.Finish is null && Drawn(s) == 0), "a contrast theme still draws the reflection or the edges");
            foreach (var part in new FrameworkElement[] { main, card, satellite })
                Require(Color((Brush)part.FindResource("TextSecondaryBrush")) == "#A1A1AD" && Color((Brush)part.FindResource("TextTertiaryBrush")) == "#6F6F7B" && Color((Brush)part.FindResource("AccentBrush")) == Hex(frost.Accent),
                    "a contrast theme keeps the glass text or accent");
            main.GlassLight.Point(new Point(0, 40));
            Pump();
            Require(!main.GlassLight.Lit, "a contrast theme has a pointer light");
            ThemeManager.ContrastOverride = false;
            ThemeManager.RefreshTransparency();
            Settle();
            Require(IsRim(main.Surface.BorderBrush, g) && main.GlassLight.Finish == g && main.GlassSheen.Finish == g, "the glass did not come back after the contrast theme");

            main.SetOpen(false, animate: false);
            Require(main.GlassLight.Visibility == Visibility.Collapsed && !main.GlassLight.Lit, "the glow stays after the panel closed");
            Require(main.GlassSheen is { Collapsed: 1, Reflect: 1 } && main.GlassSheen.BottomRadius == NotchWindow.PillR, "the closed pill does not have the collapsed reflection");
        }
        finally
        {
            ThemeManager.TransparencyOffOverride = ThemeManager.ContrastOverride = null;
            Motion.Refresh(false);
            styles.Select("default");
            Settle();
        }

        // The brightness of the surface's left edge just inside the rim and well inside it, at a third of its height.
        static (double Near, double Far) Edge(NotchWindow w, int near, int far)
        {
            var px = Render(w.Surface);
            var y = (int)(w.Surface.ActualHeight / 3);
            return (Luma(px, near, y), Luma(px, far, y));
        }

        static double Light(NotchWindow w, Point at)
        {
            w.GlassLight.Point(at);
            for (var i = 0; i < 100 && !w.GlassLight.Lit; i++) Pump();
            var px = Render(w.Surface);
            return Luma(px, 0, 40); // the rim itself, at the pointer
        }
    }

    /// <summary>A surface with Frost's light against the same surface without it (spec/themes.md, Reflection and Edges): the bright upper left, the
    /// quiet middle, the second pool on the right, the lower bevel and both catchlights.</summary>
    static void Lit(Border surface, GlassSheen sheen, string what)
    {
        var lit = Render(surface);
        sheen.Visibility = Visibility.Hidden;
        surface.UpdateLayout();
        var plain = Render(surface);
        sheen.Visibility = Visibility.Visible;
        surface.UpdateLayout();
        int w = (int)surface.ActualWidth, h = (int)surface.ActualHeight;
        double Gain(int x, int y) => Luma(lit, x, y) - Luma(plain, x, y);
        double Most(int x0, int y0, int x1, int y1)
        {
            var most = double.MinValue;
            for (var x = Math.Max(0, x0); x <= Math.Min(w - 1, x1); x++)
                for (var y = Math.Max(0, y0); y <= Math.Min(h - 1, y1); y++) most = Math.Max(most, Gain(x, y));
            return most;
        }
        double wash = Gain((int)(0.15 * w), 2), middle = Gain((int)(0.62 * w), (int)(0.60 * h)), pool = Gain((int)(0.86 * w), (int)(0.30 * h));
        double bevel = Gain(w / 2, h - 2), topLeft = Gain(0, 1), bottomRight = Most(w - 8, h - 8, w - 1, h - 1);
        Require(wash > 8 && pool > 2 && middle < 5 && middle < wash / 2 && bevel > 3 && topLeft > 12 && bottomRight > 3,
            $"{what}: the glass light is not where it belongs (wash {wash:0.0}, middle {middle:0.0}, pool {pool:0.0}, bevel {bevel:0.0}, catchlights {topLeft:0.0} and {bottomRight:0.0})");
    }

    /// <summary>A Settings tile's glass edges against the same tile without its light (spec/themes.md, Edges): both catchlights on the rim's own pixels,
    /// where the reflection never reaches, and the lower bevel at the bottom middle, below the card and clear of the reflection.</summary>
    static void Edged(Border surface, GlassSheen sheen, string what)
    {
        var lit = Render(surface);
        sheen.Visibility = Visibility.Hidden;
        surface.UpdateLayout();
        var plain = Render(surface);
        sheen.Visibility = Visibility.Visible;
        surface.UpdateLayout();
        int w = (int)surface.ActualWidth, h = (int)surface.ActualHeight;
        double Gain(int x, int y) => Math.Abs(Luma(lit, x, y) - Luma(plain, x, y));
        // The straight rim just past each corner: top and left near the top left, bottom and right near the bottom right.
        double Rim(IEnumerable<(int X, int Y)> at) => at.Max(p => Gain(p.X, p.Y));
        var run = Enumerable.Range(8, 12).ToList();
        double topLeft = Rim(run.Select(i => (i, 0)).Concat(run.Select(i => (0, i)))), bottomRight = Rim(run.Select(i => (w - 1 - i, h - 1)).Concat(run.Select(i => (w - 1, h - 1 - i))));
        double bevel = Gain(w / 2, h - 2);
        Require(topLeft > 4 && bottomRight > 4 && bevel > 8, $"{what}: the catchlights or the bevel are not drawn (catchlights {topLeft:0.0} and {bottomRight:0.0}, bevel {bevel:0.0})");
    }

    /// <summary>How many things an element draws itself.</summary>
    static int Drawn(FrameworkElement e)
    {
        if (e.IsVisible && e.ActualWidth >= 1 && e.ActualHeight >= 1) Render(e); // draws what is out of date
        return VisualTreeHelper.GetDrawing(e) is { } d ? d.Children.Count : 0;
    }

    /// <summary>The accent a style uses on the surfaces: the glass accent for glass.</summary>
    static Color Accent(ThemeFile t) => t.IsGlass ? ThemeManager.GlassAccent(t.Accent) : t.Accent;

    /// <summary>Readable light (spec/themes.md): the bounded light colors, the glass accent of every valid fixture and the composed tint.</summary>
    static void ReadableLight()
    {
        var cap = ThemeManager.GlassCap;
        static bool Within(Color c, Color cap) => c.R <= cap.R && c.G <= cap.G && c.B <= cap.B;
        // E by hand: Frost's rimStart #F4F9FF scales by 68 / 249, its rimEnd #5D6B82 by 68 / 107.
        Require(Hex(ThemeManager.Bounded(Rgb("#F4F9FF"))) == "#434446" && Hex(ThemeManager.Bounded(Rgb("#5D6B82"))) == "#3B4453" && Hex(ThemeManager.Bounded(Rgb("#2030FF"))) == "#0D146A"
            && Hex(ThemeManager.Bounded(Rgb("#000000"))) == "#000000" && Hex(ThemeManager.Bounded(Rgb("#003000"))) == "#003000", "E does not scale to the cap as the contract says");
        Require(Hex(ThemeManager.GlassSecondary) == "#BFC1D0" && Hex(ThemeManager.GlassTertiary) == "#9B9BAD" && ThemeManager.ContrastRatio(ThemeManager.GlassSecondary, cap) >= 5.05
            && ThemeManager.ContrastRatio(ThemeManager.GlassTertiary, cap) >= 3.25 && ThemeManager.ContrastRatio(Rgb("#F4F4F7"), cap) >= 8.25, "glass text does not reach its contrast on #44446A");

        using var cases = JsonDocument.Parse(File.ReadAllBytes(Fixture("cases.json")));
        var themes = cases.RootElement.GetProperty("valid").EnumerateArray().Select(c => ThemeFile.Load(Fixture(c.GetProperty("file").GetString()!), out _)!).Concat(BuiltIns.Select(SurfaceStyles.BuiltIn)).ToList();
        foreach (var t in themes)
        {
            if (t.Glass is { } g) Require(Within(ThemeManager.Bounded(g.RimStart), cap) && Within(ThemeManager.Bounded(g.RimEnd), cap), $"{t.Name}: E of a rim color passes the cap");
            var accent = ThemeManager.GlassAccent(t.Accent, out var lift);
            Require(ThemeManager.ContrastRatio(accent, cap) >= 4.5 && lift <= 0.25 + 1e-9 && ThemeManager.ContrastRatio(Rgb("#0B0B0D"), accent) > 7, $"{t.Name}: the glass accent {Hex(accent)} needs {lift}");
        }
        Require(ThemeManager.GlassAccent(Rgb("#CFE4FF")) == Rgb("#CFE4FF"), "Frost's accent changes on glass");
        // The darkest accent the file rules allow, a grey: lifted, at most 0.25.
        var grey = Rgb("#A2A19E");
        var lifted = ThemeManager.GlassAccent(grey, out var greyLift);
        Require(21 * grey.R + 72 * grey.G + 7 * grey.B >= 16100 && lifted != grey && greyLift is > 0 and <= 0.25 + 1e-9, $"the darkest grey accent is lifted by {greyLift}");

        // The tint at its brightest bound, opacity 85 over white, with the brightest rims at sheen 100 and the collapsed lift: at or below the cap everywhere.
        var worst = new ThemeFile("Worst", Rgb("#101031"), Rgb("#101031"), Rgb("#2C2C48"), Rgb("#606080"), Rgb("#FFFFFF"), 85, new GlassFinish(Colors.White, Colors.White, 100));
        var (picture, _) = Standalone(worst, 300, 60, collapsed: 1, white: true);
        for (var x = 0; x < 300; x += 6)
            for (var y = 0; y < 60; y += 3)
            {
                var p = Pixel(picture, x, y);
                Require(p.R <= cap.R + 1 && p.G <= cap.G + 1 && p.B <= cap.B + 1, $"the tint under text is {p} at {x},{y}");
            }
    }

    /// <summary>The reflection's three lights as drawn, against the contract's formula composed by hand over black (spec/themes.md, Reflection).</summary>
    static void Reflection()
    {
        var frost = SurfaceStyles.BuiltIn("frost");
        var g = frost.Glass!;
        const int w = 400, h = 100;
        Color wash = ThemeManager.Bounded(g.RimStart), pool = ThemeManager.Bounded(g.RimEnd);
        foreach (var collapsed in new[] { 1.0, 0.0 })
        {
            var lift = collapsed == 1 ? GlassSheen.CollapsedLift : 1;
            var (picture, _) = Standalone(frost, w, h, collapsed, white: false);
            (double R, double G, double B, double A) Expected(double px, double py)
            {
                double x = px + 0.5, y = py + 0.5, r = 0, gg = 0, b = 0, total = 1;
                void Over(Color c, double a) { r = r * (1 - a) + c.R * a; gg = gg * (1 - a) + c.G * a; b = b * (1 - a) + c.B * a; total *= 1 - a; }
                double Ellipse(double cx, double cy, double rx, double ry) => Math.Sqrt(Math.Pow((x - cx * w) / (rx * w), 2) + Math.Pow((y - cy * h) / (ry * h), 2));
                Over(wash, lift * GlassSheen.WashAlpha(g) * GlassSheen.Fade(Ellipse(0.15, 0, 0.60, 1.10)));
                Over(pool, lift * GlassSheen.HighlightAlpha(g) * GlassSheen.Fade(Ellipse(0.86, 0.30, 0.32, 0.90)));
                // The satin: distance from the line through (0.40 w, 0.50 h) rising to the right at 60°, over half of 0.12 w.
                var across = Math.Abs((x - 0.40 * w) * Math.Sin(Math.PI / 3) + (y - 0.50 * h) * Math.Cos(Math.PI / 3)) / (0.06 * w);
                Over(wash, GlassSheen.SatinAlpha(g) * GlassSheen.Fade(across));
                return (r, gg, b, 1 - total);
            }
            foreach (var (x, y) in new[] { (60, 0), (60, 50), (20, 90), (150, 30), (344, 30), (300, 60), (380, 10), (180, 50), (170, 20), (190, 80), (248, 60), (100, 99), (250, 5) })
            {
                var e = Expected(x, y);
                var p = Pixel(picture, x, y);
                Require(Math.Abs(p.R - e.R) <= 3 && Math.Abs(p.G - e.G) <= 3 && Math.Abs(p.B - e.B) <= 3, $"the reflection ({(collapsed == 1 ? "collapsed" : "open")}) at {x},{y} is {p}, not {e.R:0},{e.G:0},{e.B:0}");
            }
            // The quiet middle: below alpha 0.10 there, with the three together.
            Require(Expected(0.62 * w, 0.60 * h).A < 0.10, "the middle is not quiet");
        }
    }

    /// <summary>A glass tint with its light on its own, over black or white: no outline, so no catchlights; the bevel off.</summary>
    static (BitmapSource Picture, int Width) Standalone(ThemeFile t, int w, int h, double collapsed, bool white)
    {
        var sheen = new GlassSheen { Finish = t.Glass, Collapsed = collapsed, Edges = false };
        var tint = new Border { Background = ThemeManager.Background(t), Child = sheen };
        var back = new Border { Width = w, Height = h, Background = white ? Brushes.White : Brushes.Black, Child = tint };
        if (!white) tint.Background = Brushes.Transparent; // the light alone, over black
        back.Measure(new Size(w, h));
        back.Arrange(new Rect(0, 0, w, h));
        back.UpdateLayout();
        var picture = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        picture.Render(back);
        picture.Freeze();
        return (picture, w);
    }

    static Color Pixel(BitmapSource picture, int x, int y)
    {
        var bgra = new byte[4];
        picture.CopyPixels(new Int32Rect(x, y, 1, 1), bgra, 4, 0);
        return System.Windows.Media.Color.FromArgb(bgra[3], bgra[2], bgra[1], bgra[0]);
    }

    static Color Rgb(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    /// <summary>Lets a frame pass: the pointer light moves on the next one.</summary>
    static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
        Thread.Sleep(10);
        Settle();
    }

    /// <summary>An element as it draws itself, from its own top left corner: the window's whole tree is drawn (an element drawn on its own is
    /// shifted by its place in the window) and the element cut out of it.</summary>
    static (BitmapSource Picture, int Width) Render(FrameworkElement e)
    {
        var top = (Visual)e;
        while (VisualTreeHelper.GetParent(top) is Visual parent) top = parent;
        var at = e.TransformToAncestor(top).Transform(new Point()) + VisualTreeHelper.GetOffset(top);
        var size = VisualTreeHelper.GetDescendantBounds(top);
        var whole = new RenderTargetBitmap((int)Math.Ceiling(Math.Max(size.Right, at.X + e.ActualWidth)), (int)Math.Ceiling(Math.Max(size.Bottom, at.Y + e.ActualHeight)), 96, 96, PixelFormats.Pbgra32);
        whole.Render(top);
        int w = (int)Math.Ceiling(e.ActualWidth), h = (int)Math.Ceiling(e.ActualHeight);
        var picture = new CroppedBitmap(whole, new Int32Rect((int)Math.Round(at.X), (int)Math.Round(at.Y), w, h));
        picture.Freeze();
        return (picture, w);
    }

    static double Luma((BitmapSource Picture, int Width) px, int x, int y)
    {
        var bgra = new byte[4];
        px.Picture.CopyPixels(new Int32Rect(x, y, 1, 1), bgra, 4, 0);
        return 0.0722 * bgra[0] + 0.7152 * bgra[1] + 0.2126 * bgra[2];
    }

    /// <summary>Keeps a picture of a check's surface next to the test output, for a person to look at.</summary>
    static void Snap(FrameworkElement e, string name)
    {
        var dir = Environment.GetEnvironmentVariable("QNOTCH_TEST_PICTURES");
        if (string.IsNullOrEmpty(dir)) return;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(Render(e).Picture));
        using var file = File.Create(Path.Combine(dir, name));
        encoder.Save(file);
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

    /// <summary>A glass rim: rimStart at the top to rimEnd at the bottom, at 0.35 + 0.65 × sheen / 100.</summary>
    static bool IsRim(Brush? b, GlassFinish g) => b is LinearGradientBrush { StartPoint: { X: 0, Y: 0 }, EndPoint: { X: 0, Y: 1 } } r && r.GradientStops.Count == 2
        && r.GradientStops[0].Color == g.RimStart && r.GradientStops[1].Color == g.RimEnd && Math.Abs(r.Opacity - (0.35 + 0.65 * g.Sheen / 100.0)) < 1e-9;

    /// <summary>An inset card outline: mix(border, #000000, 0.4) at the top to mix(border, rimEnd, 0.2) at the bottom.</summary>
    static bool IsInset(Brush? b, ThemeFile t) => b is LinearGradientBrush { StartPoint: { X: 0, Y: 0 }, EndPoint: { X: 0, Y: 1 }, Opacity: 1 } r && r.GradientStops.Count == 2
        && r.GradientStops[0].Color == ThemeManager.Mix(t.Border, Colors.Black, 0.4) && r.GradientStops[1].Color == ThemeManager.Mix(t.Border, t.Glass!.RimEnd, 0.2);

    /// <summary>A theme read from a file has exactly the fixture's values, glass included.</summary>
    static bool Matches(ThemeFile t, JsonElement want)
    {
        var version = want.GetProperty("version").GetInt32();
        var ok = t.Name == want.GetProperty("name").GetString() && t.Opacity == want.GetProperty("opacity").GetInt32() && t.IsGlass == (version == 2)
            && new[] { ("top", t.Top), ("bottom", t.Bottom), ("card", t.Card), ("border", t.Border), ("accent", t.Accent) }.All(p => Hex(p.Item2) == want.GetProperty(p.Item1).GetString());
        return ok && (t.Glass is not { } g || (want.GetProperty("material").GetString() == "glass" && Hex(g.RimStart) == want.GetProperty("rimStart").GetString()
            && Hex(g.RimEnd) == want.GetProperty("rimEnd").GetString() && g.Sheen == want.GetProperty("sheen").GetInt32()));
    }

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
