using System.IO;
using System.Text;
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
using System.Windows.Threading;
using QNotch.Core;
using QNotch.Interop;
using QNotch.Modules;
using QNotch.Modules.Stats;
using QNotch.Shell;
using QNotch.Shell.GameMode;
using QNotch.Shell.Settings;
using QNotch.Theme;

/// <summary>Picture themes (spec/picture-themes.md, Checks).</summary>
internal static partial class ThemeChecks
{
    const string Blocks = "pictures/valid/blocks.qnotchpack";
    const string Mixed = "pictures/valid/mixed-entries.qnotchpack";

    static ThemeError? Problem(string path) => ThemeCollection.Load(path, out var error) is { } pack && pack.Prepare(out error) ? null : error;

    /// <summary>For authors (<c>--check-theme file</c>): what is wrong with a collection, and where.</summary>
    public static int CheckTheme(string path)
    {
        var error = Problem(path);
        Console.WriteLine(error is null ? "OK" : $"{Code(error.Code)}{(error.At is { } at ? " at " + at : "")}");
        return error is null ? 0 : 1;
    }

    /// <summary>Every shared fixture.</summary>
    public static void PictureFiles()
    {
        using var cases = JsonDocument.Parse(File.ReadAllBytes(Fixture("pictures/cases.json")));
        var listed = new List<string>();
        foreach (var c in cases.RootElement.GetProperty("valid").EnumerateArray())
        {
            var file = c.GetProperty("file").GetString()!;
            listed.Add(file);
            var pack = ThemeCollection.Load(Fixture("pictures/" + file), out var error);
            Require(pack is not null && pack.Prepare(out error) && error is null, $"pictures/{file}: {error}");
            var want = c.GetProperty("themes").EnumerateArray().Select(t => (Version: t.GetProperty("version").GetInt32(), Name: t.GetProperty("name").GetString(), Pictures: t.GetProperty("pictures").GetInt32(), Parts: t.GetProperty("parts").GetInt32(), Frames: t.GetProperty("frames").GetInt32()));
            var got = pack!.Themes.Select(t => (Version: t.Pictures?.Version ?? 2, (string?)t.Name, Pictures: t.Pictures?.Pictures.Count ?? 0, Parts: t.Pictures?.Parts.Count ?? 0, Frames: t.Pictures?.Frames.Count ?? 0));
            Require(got.SequenceEqual(want), $"pictures/{file} is read as {string.Join(", ", got)}");
            Require(pack.Themes.All(t => t.Pictures is { } p ? !t.IsGlass && p.Pictures.Values.All(i => !i.IsDecoded) : t.IsGlass), $"pictures/{file}: a theme is of another kind, or stays decoded without being shown");
            Require(pack.Installed.Span.SequenceEqual(File.ReadAllBytes(Fixture("pictures/" + file))), $"pictures/{file} would be installed as other bytes");
        }
        foreach (var c in cases.RootElement.GetProperty("invalid").EnumerateArray())
        {
            var file = c.GetProperty("file").GetString()!;
            listed.Add(file);
            var error = Problem(Fixture("pictures/" + file));
            var at = c.TryGetProperty("at", out var a) ? a.GetString() : null;
            Require(error is not null && Code(error.Code) == c.GetProperty("error").GetString() && error.At == at, $"pictures/{file}: {error}, not at {at}");
        }
        var files = new[] { "valid", "invalid" }.SelectMany(d => Directory.GetFiles(Fixture("pictures/" + d)).Select(f => d + "/" + Path.GetFileName(f)));
        Require(files.Order(StringComparer.Ordinal).SequenceEqual(listed.Order(StringComparer.Ordinal)), "a picture fixture is not in pictures/cases.json, or is listed twice");

        // The size: version 2 has its own limit, version 1 keeps the old one.
        static ThemeError? Padded(string file, int length)
        {
            var bytes = File.ReadAllBytes(Fixture(file));
            return ThemeCollection.Read(bytes.Concat(Enumerable.Repeat((byte)' ', length - bytes.Length)).ToArray(), out var e) is null ? e : null;
        }
        Require(Padded(Blocks, 8 * 1024 * 1024) is null && Padded(Blocks, 8 * 1024 * 1024 + 1) == new ThemeError(ThemeErrorCode.TooLarge), "the limit of a version 2 collection is another");
        Require(Padded("packs/valid/one.qnotchpack", 65536) is null && Padded("packs/valid/one.qnotchpack", 65537) == new ThemeError(ThemeErrorCode.TooLarge), "the limit of a version 1 collection is another");
        PictureKinds();
        PictureExtensions();
        // A picture theme is never a theme file of its own.
        using var blocks = JsonDocument.Parse(File.ReadAllBytes(Fixture(Blocks)));
        Require(ThemeFile.Read(Encoding.UTF8.GetBytes(blocks.RootElement.GetProperty("themes")[0].GetRawText()), out var single) is null && single is not null, "a theme file can have pictures");
    }

    static void PictureExtensions()
    {
        var fixture = File.ReadAllBytes(Fixture(Mixed));
        var entries = ThemeCollection.Read(fixture, out _)!.Themes;
        Require(entries[1].Pictures is { Pill: { Agents: true, Line: true }, Level: not null } &&
            entries[2].Pictures is { Rounded: true, Light: true } &&
            entries[3].Pictures!.Parts is [{ Media: { Start: 0, End: 180 } }, { Hours.Count: 24 }],
            "an extended entry silently discarded its display settings");

        void Reject(int index, Action<JsonNode> edit)
        {
            var pack = JsonNode.Parse(fixture)!;
            edit(pack["themes"]![index]!);
            var result = ThemeCollection.Read(JsonSerializer.SerializeToUtf8Bytes(pack), out var error);
            Require(result is null && error?.Code == ThemeErrorCode.Collection, $"an invalid change to entry {index} was accepted");
        }
        Reject(1, t => t["opacity"] = 99);
        Reject(1, t => t["level"]!["extra"] = 1);
        Reject(1, t => t["level"]!["edge"] = "#000000FF");
        Reject(2, t => t["typeface"] = "file:///font.ttf");
        Reject(2, t => t["appearance"] = "dark");
        Reject(2, t => t["accent"] = "#AAAAAA");
        Reject(2, t => t["version"] = 3);
        Reject(2, t => t["level"] = new JsonObject { ["fill"] = "#FFFFFF", ["edge"] = "#FFFFFF" });
        Reject(3, t => t["version"] = 3);
        Reject(3, t => t["parts"]![1]!["hours"]![23] = "unknown");
        Reject(3, t => t["parts"]![1]!["media"] = t["parts"]![0]!["media"]!.DeepClone());
        Reject(3, t => t["parts"]![0]!["media"]!["angles"]![0] = -181);
        Reject(3, t => t["parts"]![0]!["media"]!["pivot"]![1] = 13);
        Reject(3, t => t["parts"]![0]!["media"]!["cover"]![2] = 0);
        Reject(3, t => t["parts"]![0]!["media"]!["arm"] = "unknown");
        Reject(3, t => t["parts"]![0]!["media"]!.AsObject().Remove("pivot"));
        Reject(3, t => t["parts"]![0]!["pictures"] = new JsonObject { ["playing"] = "dot" });
        Reject(3, t => t["parts"]![0]!["panel"] = new JsonObject { ["x"] = -12, ["y"] = -4 });
        Reject(3, t => t["parts"]![0]!["pointer"] = new JsonObject { ["over"] = "square" });
    }

    /// <summary>Every kind of PNG is read, and one changed byte in its pixel data is found.</summary>
    static void PictureKinds()
    {
        var text = File.ReadAllText(Fixture("pictures/valid/limits.qnotchpack"));
        using var json = JsonDocument.Parse(text);
        var name = new string('x', 24); // nothing uses this one
        var own = json.RootElement.GetProperty("themes")[0].GetProperty("pictures").GetProperty(name).GetString()!;
        ThemeError? With(byte[] png)
        {
            ThemeError? error = null;
            return ThemeCollection.Read(Encoding.UTF8.GetBytes(text.Replace($"\"{name}\": \"{own}\"", $"\"{name}\": \"{Convert.ToBase64String(png)}\"")), out error) is { } pack && pack.Prepare(out error) ? null : error;
        }
        var palette = new BitmapPalette([Colors.Black, System.Windows.Media.Color.FromRgb(8, 8, 8)]);
        foreach (var (format, colors) in new (PixelFormat, BitmapPalette?)[] { (PixelFormats.Gray8, null), (PixelFormats.Gray16, null), (PixelFormats.Bgr24, null), (PixelFormats.Bgra32, null), (PixelFormats.Rgba64, null), (PixelFormats.Indexed1, palette), (PixelFormats.Indexed4, palette), (PixelFormats.Indexed8, palette) })
            foreach (var (width, height) in new[] { (1, 1), (3, 2), (9, 7), (13, 5), (64, 33) })
                foreach (var interlace in new[] { PngInterlaceOption.Off, PngInterlaceOption.On })
                {
                    var stride = (width * format.BitsPerPixel + 7) / 8;
                    var encoder = new PngBitmapEncoder { Interlace = interlace };
                    encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, format, colors, new byte[stride * height], stride)));
                    using var stream = new MemoryStream();
                    encoder.Save(stream);
                    var png = stream.ToArray();
                    var what = $"a {format} PNG of {width} x {height}, interlace {interlace}";
                    Require(With(png) is null, $"{what}: {With(png)}");
                    // The last bytes of the pixel data are its checksum.
                    var end = png.AsSpan().LastIndexOf("IEND"u8) - 4 - 4 - 1;
                    png[end] ^= 0x55;
                    Require(With(png) is { Code: ThemeErrorCode.Collection }, $"{what} with a changed byte is used");
                }
    }

    /// <summary>Importing and starting: what is stored, what is read when, and that a bad file changes nothing.</summary>
    public static void PictureImport() => InFolder(dir =>
    {
        var pack = Path.Combine(dir, "collection.qnotchpack");
        var general = new GeneralSettings();
        var applied = new List<ThemeFile?>();
        var styles = new SurfaceStyles(general, applied.Add, dir);
        Require(styles.Import(Fixture(Blocks)) is null && styles is { Selected: "pack-1", CanExport: false, Current: { Name: "Blocks", Pictures: not null } } && ReferenceEquals(applied[^1], styles.Current), "a picture collection is not installed and shown");
        Require(File.ReadAllBytes(pack).SequenceEqual(File.ReadAllBytes(Fixture(Blocks))), "the installed copy is not the picked file");
        var export = Path.Combine(dir, "export.qnotchtheme");
        Require(styles.Export(export) is not null && !File.Exists(export), "a picture theme is exported as a theme file");

        // Nothing of a bad file stays, whatever is wrong with it.
        using var cases = JsonDocument.Parse(File.ReadAllBytes(Fixture("pictures/cases.json")));
        var (shown, count) = (styles.Current, applied.Count);
        foreach (var c in cases.RootElement.GetProperty("invalid").EnumerateArray())
            Require(styles.Import(Fixture("pictures/" + c.GetProperty("file").GetString())) is not null, $"{c.GetProperty("file")} was installed");
        Require(ReferenceEquals(styles.Current, shown) && applied.Count == count && general.Style == "pack-1" && File.ReadAllBytes(pack).SequenceEqual(File.ReadAllBytes(Fixture(Blocks))), "a refused collection changed something");
        Require(Directory.GetFiles(dir).Length == 1, "a refused collection left a file");

        // Only what shows is decoded.
        var pictures = styles.Current!.Pictures!;
        _ = pictures.Pictures["block"].Image;
        styles.Select("midnight");
        Require(pictures.Pictures.Values.All(p => !p.IsDecoded), "the pictures stay decoded after another style was chosen");
        styles.Select("pack-1");
        Require(styles.Selected == "pack-1" && ReferenceEquals(applied[^1], shown), "the picture theme does not come back");

        // The next start reads the collection only when it shows.
        var next = new SurfaceStyles(new GeneralSettings { Style = "midnight" }, applied.Add, dir);
        Require(next.CollectionIsUnread && next.Collection is [{ Name: "Blocks" }] && !next.CollectionIsUnread, "a start with another style reads the collection, or Settings does not");
        next = new SurfaceStyles(new GeneralSettings { Style = "pack-1" }, applied.Add, dir);
        Require(next.Selected == "pack-1" && applied[^1]?.Pictures is not null, "the next start does not show the picture theme");

        // A picture that is damaged on disk: Default, and the file stays.
        File.Copy(Fixture("pictures/invalid/picture-damaged.qnotchpack"), pack, overwrite: true);
        var settings = new GeneralSettings { Style = "pack-1" };
        next = new SurfaceStyles(settings, applied.Add, dir);
        Require(next.Selected == "default" && applied[^1] is null && settings.Style == "pack-1" && File.Exists(pack), "a damaged picture in the installed copy does not start as Default");

        Require(next.Import(Fixture(Mixed)) is null && File.ReadAllBytes(pack).SequenceEqual(File.ReadAllBytes(Fixture(Mixed))), "a mixed collection changed on import");
        next.Select("pack-3");
        next = new SurfaceStyles(settings, applied.Add, dir);
        Require(next is { Selected: "pack-3", Current.Pictures.Light: true, CanExport: false }, "the selected light entry was lost after restart");
        next.Select("pack-5");
        Require(next.CanExport, "a glass entry in a mixed collection lost export");
    });

    /// <summary>The limits of the states that come from a reading.</summary>
    public static void PictureStates()
    {
        Require(PictureTheme.States.SequenceEqual(["agent-waiting", "timer-ended", "battery-low", "timer", "cpu-high", "agent-working", "playing", "paused", "rest"]), "the states have another order than the contract's");
        var stats = new StatsModule();
        void Battery(int? level, bool charging, bool battery = true) => stats.SetStates(new StatsSample(10, null, 1, 2, null, null, battery, level, charging));
        bool Low(int? level, bool charging = false, bool battery = true) { Battery(level, charging, battery); return stats.BatteryLow.On; }
        Require(!Low(21) && Low(20) && stats.BatteryLow.Text == "20%" && !Low(20, charging: true) && Low(3) && !Low(null) && !Low(3, battery: false), "battery-low has another limit");
        bool Hot(int cpu) { stats.SetStates(new StatsSample(cpu, null, 1, 2, null, null, false, null, false)); return stats.CpuHigh.On; }
        Require(!Hot(85) && !Hot(84) && !Hot(99) && Hot(85) && stats.CpuHigh.Text == "CPU 85%", "cpu-high does not begin with the second busy reading in a row");
        Require(Hot(70) && !Hot(69) && stats.CpuHigh.Text == "" && !Hot(84) && !Hot(90) && Hot(90), "cpu-high does not end under 70%");
    }

    /// <summary>Only the picture themes (<c>--picture-themes</c>). Needs the app's styles.</summary>
    public static void PicturesAlone() => InFolder(Pictures);

    /// <summary>The whole notch with a picture theme: the line, the parts and the frames. Runs on the STA thread of an app with the theme loaded.</summary>
    static void Pictures(string dir)
    {
        var (windows, transparency, contrast, still) = (Motion.WindowsOverride, ThemeManager.TransparencyOffOverride, ThemeManager.ContrastOverride, Stillness.Override);
        Stillness.Override = false; // the display of this PC may be asleep, and then the level would rest
        Motion.WindowsOverride = true; // a build server has Windows' animations off, and then nothing would move
        Motion.Refresh(userReduce: true); // everything is in its place at once, but where a check is about movement
        (ThemeManager.TransparencyOffOverride, ThemeManager.ContrastOverride) = (false, false);
        ThemeManager.Apply(new GeneralSettings { Theme = ThemeChoice.Dark });
        try
        {
            FramePixels();
            Alignment();
            using (var stage = new PictureStage())
            {
                PictureValues();
                PictureLine(stage);
                PictureIndicators(stage);
                PictureParts(stage);
                PicturePanel(stage);
                PanelOnly(stage);
                PictureReactions(stage);
                PictureFrames(stage);
                PictureControls(stage);
                UsageBars(stage);
                FramedRow(stage);
                HangingButtons(stage);
                CardSlices(stage);
                PicturePalette(stage);
                PicturePlayer(stage);
            }
            PictureTile(dir);
        }
        finally
        {
            ThemeManager.SetStyle(null);
            (Motion.WindowsOverride, ThemeManager.TransparencyOffOverride, ThemeManager.ContrastOverride, Stillness.Override) = (windows, transparency, contrast, still);
            Motion.Refresh(userReduce: false);
        }
    }

    static void PicturePalette(PictureStage stage)
    {
        var themes = ThemeCollection.Load(Fixture(Mixed), out _)!.Themes;
        Color BrushColor(string name) => ((SolidColorBrush)stage.Window.FindResource(name)).Color;
        var normal = stage.Window.FontFamily;
        var satellite = new Satellite(stage.Window, Monitors.Get(0), stage.Segments, stage.Shell.Presentation, stage.Shell.Parts);
        stage.Wear(themes[2]);
        Require(!ThemeManager.IsNotchDark && BrushColor("OnAccentBrush") == Colors.White && stage.Window.FontFamily != normal &&
            satellite.FontFamily == stage.Window.FontFamily,
            "light ink or the requested face did not reach the notch");
        foreach (var key in new[] { "WarningBrush", "DangerBrush", "SuccessBrush" })
            Require(themes[2].Pictures!.Surfaces.All(s => Contrast.Luminance(BrushColor(key)) < Contrast.Luminance(s)), "light status ink was not darkened");
        stage.Wear(themes[1]);
        Require(satellite.FontFamily == normal, "the satellite kept the previous font");
        satellite.Close();
        Require(ThemeManager.IsNotchDark && BrushColor("CardBrush").A == 153 && stage.Window.FontFamily == normal, "the previous palette stayed");
        Require(QNotch.Theme.Liquid.LiquidPalette.SolidCard(stage.Window) is SolidColorBrush { Color.A: 255 }, "terminal background became translucent");
        ThemeManager.TransparencyOffOverride = true;
        ThemeManager.RefreshTransparency();
        Require(BrushColor("CardBrush").A == 255 && BrushColor("CardHoverBrush").A == 255, "a card stayed translucent");
        ThemeManager.TransparencyOffOverride = false;
        stage.Wear(null);
    }

    /// <summary>A real shell with a few made-up segments, states and cards, far outside every display.</summary>
    sealed class PictureStage : IDisposable
    {
        public readonly NotchWindow Window = new() { Offscreen = true };
        public readonly ShellController Shell;
        public readonly Registry<SegmentDescriptor> Segments = new();
        public readonly Registry<PillState> Sources = new();
        public readonly QNotch.Modules.Agents.AgentsState Agents = new();
        public readonly CardLayout Cards;
        public readonly Dictionary<string, PillState> States;
        public readonly ThemeFile Theme = ThemeCollection.Load(Fixture(Blocks), out _)!.Themes[0];

        public PictureStage()
        {
            TextBlock Text(string t) => new() { Text = t, VerticalAlignment = VerticalAlignment.Center };
            Segments.Register(new("media.pill", SegmentSlot.PillLeft, 10, () => Text("song")));
            Segments.Register(new("updates.pill", SegmentSlot.PillRight, 1, () => new Button
            {
                Content = UpdatesSection.UpdateGlyph, Style = (Style)Application.Current.FindResource("IconButton"), Width = 22, Height = 22,
            }));
            Segments.Register(new("agents.pill", SegmentSlot.PillRight, 2, () => QNotch.Modules.Agents.AgentsViews.Segment(Agents)));
            Segments.Register(new("stats.pill", SegmentSlot.PillRight, 10, () => Text("stats")));
            Segments.Register(new("capture.pill", SegmentSlot.PillRight, 20, () => Text("microphone")));
            Segments.Register(new("media.glance", SegmentSlot.Glance, 10, () => Text("song below")));
            Segments.Register(new("note.glance", SegmentSlot.Glance, 20, () => Text("note below")));
            var states = Sources;
            States = PictureTheme.States.SkipLast(1).Select((id, i) => new PillState(id, id is "playing" or "paused" ? "media.pill" : "stats.pill", ((char)(0xE700 + i)).ToString())).Append(new(PillStates.ClockId, "stats.pill", "")).ToDictionary(s => s.Id);
            foreach (var s in States.Values) states.Register(s);

            var store = new SettingsStore { ReadOnly = true };
            store.Save("gamemode", new GameModeSettings());
            store.Save("windows-presentation", new WindowsPresentationSettings());
            store.Save("hotkeys", new ShortcutSettings());
            var general = new GeneralSettings { LeaveDelayMs = 600_000, HoverDwellMs = 0, MakeRoomForTabs = false }; // the last one looks at what is under the notch on this desktop
            var cards = new Registry<CardDescriptor>();
            cards.Register(new("one", "One", 1, () => new Slider { Maximum = 100, Value = 50, VerticalAlignment = VerticalAlignment.Bottom })); // for following
            cards.Register(new("two", "Two", 2, () => new Button { Content = "Press", Style = (Style)Application.Current.FindResource("IconButton") }, DefaultSize: CardSize.Medium));
            // So that Home scrolls. One line of text, for what a card shows.
            foreach (var i in Enumerable.Range(3, 6)) cards.Register(new("row" + i, "Row", i, () => i == 3 ? new TextBlock { Text = "Some words", VerticalAlignment = VerticalAlignment.Top } : new Border(), DefaultSize: CardSize.Medium));
            Cards = new CardLayout(cards, general);
            var tabs = new Registry<TabDescriptor>();
            Window.InitHandle();
            Shell = new ShellController(Window, general, store, new Shortcuts(new HotkeyService(Window.Source), store), new ForegroundWatcher(), Cards, tabs, new(), Segments, states: states);
            tabs.Register(new("home", "Home", "", 0, () => new HomeView(Cards, Shell)));
            tabs.Register(new("other", "Other", "", 1, () => new Border()));
            Shell.Start();
            Window.Show();
            Settle();
        }

        public void Dispose() => Window.Close();

        public void Wear(ThemeFile? theme) { ThemeManager.SetStyle(theme); Settle(); }

        /// <summary>The example theme with another part.</summary>
        public void WearPart(Func<ThemePart, ThemePart> change)
        {
            var p = Theme.Pictures!;
            Wear(Theme with { Pictures = new PictureTheme { Text = p.Text, TextSecondary = p.TextSecondary, TextTertiary = p.TextTertiary, Pictures = p.Pictures, Pill = p.Pill, Parts = [.. p.Parts.Select(change)], Frames = p.Frames, Surfaces = p.Surfaces } });
        }

        public PartsLayer Parts => Window.PartsView!;
        public StateLine? Line => Window.PillStrip.Children.OfType<StateLine>().SingleOrDefault();
        /// <summary>The line's clock, icon and text.</summary>
        public string[] Said => [.. Line!.Children.OfType<FrameworkElement>().Where(e => e.Visibility == Visibility.Visible).Select(e => e is CachedText c ? c.Text : ((TextBlock)e).Text)];
        /// <summary>The segments that show, left to right.</summary>
        public string Shown(Panel strip) => string.Join(" ", strip.Children.OfType<Border>().Where(b => b.Visibility == Visibility.Visible).Select(b => (string)b.Tag));
        /// <summary>The pill's or the panel's place in the window.</summary>
        public Rect Surface => Window.Surface.TransformToAncestor(Window.RootElement).TransformBounds(new Rect(Window.Surface.RenderSize));

        public void Clear() { foreach (var s in States.Values) s.Set(false, ""); Settle(); }
    }

    /// <summary>The pill's one line: which state, what it says, what stays next to it, and the segments back with another style.</summary>
    static void PictureLine(PictureStage stage)
    {
        var (w, usual) = (stage.Window, stage.Window.PillStrip.Margin);
        Require(stage.Line is null && stage.Shown(w.PillStrip) == "media.pill updates.pill stats.pill capture.pill" && stage.Shown(w.GlanceStrip) == "media.glance note.glance", "the pill of Default is another: " + stage.Shown(w.PillStrip));
        stage.Wear(stage.Theme);
        Require(stage.Shown(w.PillStrip) == "updates.pill capture.pill" && stage.Shown(w.GlanceStrip) == "note.glance", "next to the line: " + stage.Shown(w.PillStrip) + ", below: " + stage.Shown(w.GlanceStrip));
        Require(w.PillStrip.Children[0] == stage.Line && w.PillStrip.Margin == new Thickness(usual.Left, usual.Top, usual.Right + 48, usual.Bottom) && w.PeekStrip.Margin.Right == 22 + 48, "the pill does not keep the theme's room");
        var date = DateTime.Now.ToString(L.T("shell.date-format"), UiCulture.Dates);
        Require(stage.Said.SequenceEqual(["\uE787", date]), "at rest: " + string.Join(" | ", stage.Said));

        // From the last to the first: each one wins over all that are true already.
        stage.States[PillStates.ClockId].Set(true, "10:24");
        foreach (var id in PictureTheme.States.SkipLast(1).Reverse())
        {
            stage.States[id].Set(true, id + "!");
            Settle();
            Require(stage.Shell.States.State == id && stage.Said.SequenceEqual(["10:24", stage.States[id].Glyph, id + "!"]), $"{id}: {string.Join(" | ", stage.Said)}");
            var warns = stage.Line!.Children.OfType<TextBlock>().Count(t => t.Foreground == t.FindResource("WarningBrush"));
            Require(warns == (id == "agent-waiting" ? 2 : 0), $"{id}: {warns} parts of the line are in the warning color");
        }
        // Hidden in Settings: the state is not true, and the clock goes with its segment.
        stage.Shell.Presentation.SetSegments(["stats.pill"], false);
        Settle();
        Require(stage.Shell.States.State == "playing" && stage.Said.SequenceEqual([stage.States["playing"].Glyph, "playing!"]), "a hidden segment: " + string.Join(" | ", stage.Said));
        stage.Shell.Presentation.SetSegments(["stats.pill"], true);
        Settle();
        Require(stage.Shell.States.State == "agent-waiting", "a segment that shows again has no state");
        stage.Clear();

        stage.States["playing"].Set(true, new string('W', 60));
        Settle();
        var text = stage.Line!.Children.OfType<TextBlock>().Last();
        Require(text.ActualWidth <= StateLine.MaxText && text.TextTrimming == TextTrimming.CharacterEllipsis && text.ActualWidth > 100, $"a long title is {text.ActualWidth} wide");
        stage.Clear();

        stage.Wear(SurfaceStyles.BuiltIn("midnight"));
        Require(stage.Line is null && w.PillStrip.Margin == usual && stage.Shown(w.PillStrip) == "media.pill updates.pill stats.pill capture.pill" && stage.Shown(w.GlanceStrip) == "media.glance note.glance" && stage.Parts.Count == 0,
            "something of the picture theme stays with another style");
        stage.States["timer"].Set(true, "1m");
        Settle();
        Require(stage.Shell.States.State == PillStates.Rest, "the states are followed without a style that uses them");
        stage.Clear();
    }

    /// <summary>The parts on the pill: the place, the pictures, the moves and where they do not show.</summary>
    static void PictureParts(PictureStage stage)
    {
        var (w, parts) = (stage.Window, stage.Shell.Parts);
        stage.Wear(stage.Theme);
        ImageSource Picture(string name) => stage.Theme.Pictures!.Pictures[name].Image;
        void OnPill(string when)
        {
            var (pill, at) = (stage.Surface, stage.Parts.At(0));
            Require(stage.Parts.Count == 1 && at.Opacity == 1 && Math.Abs(at.Place.X - (pill.Right - 60)) < 0.6 && Math.Abs(at.Place.Y - 6) < 0.6 && at.Place.Size == new Size(44, 44), $"{when}: the part is at {at.Place}, the pill at {pill}");
            var content = w.PillStrip.TransformToAncestor(w.RootElement).TransformBounds(new Rect(w.PillStrip.RenderSize));
            Require(content.Right <= at.Place.Left + 0.6, $"{when}: the part covers the content, which ends at {content.Right}");
        }
        OnPill("at rest");
        Require(parts.Picture(0) == Picture("block") && UIElementAutomationPeer.CreatePeerForElement(stage.Parts) is null, "the part at rest has another picture, or a name");
        stage.States["cpu-high"].Set(true, "CPU 92%");
        Settle();
        Require(parts.Picture(0) == Picture("block"), "a state without a picture does not show the one of rest");
        stage.States["timer-ended"].Set(true, "Time is up");
        Settle();
        Require(parts.Picture(0) == Picture("block-up"), "a state does not show its picture");
        OnPill("after the content changed");
        stage.Clear();

        // What hangs out takes the pointer; what is on the pill leaves it to the pill.
        var hang = stage.Parts.At(0).Place;
        bool Takes(double y) => w.RootElement.InputHitTest(new Point(hang.X + hang.Width / 2, y)) == stage.Parts;
        Require(Takes(NotchWindow.PillH + 6) && !Takes(20), "the part takes the pointer on the pill, or not where it hangs out");

        // A move: the steps, then the state's picture, and nothing left.
        var seen = new List<string>();
        void Note(int part, bool settled) => seen.Add((settled ? "= " : "") + stage.Theme.Pictures!.Pictures.First(p => p.Value.Image == parts.Picture(part)).Key);
        void Until(Func<bool> done) { var until = Environment.TickCount64 + 5000; while (!done()) { Require(Environment.TickCount64 < until, "a move does not end: " + string.Join(", ", seen)); Settle(); Thread.Sleep(1); } }
        parts.Repainted += Note;
        Motion.Refresh(userReduce: false);
        var playing = stage.States["playing"];
        playing.Set(true, "A");
        playing.Renew();
        Settle();
        Require(parts.IsMoving, "another song starts no move");
        var began = Environment.TickCount64;
        Until(() => !parts.IsMoving);
        Require(seen.SequenceEqual(["block-up", "block", "block-up", "= block"]), "the move was " + string.Join(", ", seen));
        Require(Environment.TickCount64 - began is >= 200 and < 1500, $"a move of 300 ms took {Environment.TickCount64 - began} ms");
        seen.Clear();
        playing.Set(true, "A, live"); // the same song: its text alone is no reason to move
        Settle();
        Require(!parts.IsMoving && seen.Count == 0, "a new text starts a move");
        playing.Renew();
        Settle();
        stage.States["timer-ended"].Set(true, "Time is up");
        Settle();
        Require(!parts.IsMoving && seen[^1] == "= block-up", "a new state does not end the move: " + string.Join(", ", seen));
        stage.Clear();
        Motion.Refresh(userReduce: true);
        seen.Clear();
        playing.Set(true, "B");
        playing.Renew();
        Settle();
        Require(!parts.IsMoving && seen.SequenceEqual(["= block"]), "with reduced motion: " + string.Join(", ", seen));
        stage.Clear();
        seen.Clear();
        for (var until = Environment.TickCount64 + 300; Environment.TickCount64 < until; Thread.Sleep(5)) Settle();
        Require(seen.Count == 0, "a part is drawn again while nothing happens");
        parts.Repainted -= Note;

        // Where there is no pill there are no parts.
        w.SetTucked(true);
        Settle();
        Until(() => stage.Parts.At(0).Opacity == 0);
        Require(!Takes(NotchWindow.PillH + 6), "a part of the thin line takes the pointer");
        w.SetTucked(false);
        Until(() => stage.Parts.At(0).Opacity == 1);
        w.EnterGameBar();
        Require(stage.Parts.Visibility == Visibility.Hidden, "the parts are on the game bar");
        w.ExitGameBar();
        Settle();
        Require(stage.Parts.Visibility == Visibility.Visible, "the parts do not come back after the game bar");
        OnPill("after the game bar");

        // Another display: the same line, part and state, and room for what hangs out.
        stage.States["timer-ended"].Set(true, "Time is up");
        var satellite = new Satellite(w, Monitors.Get(0), stage.Segments, stage.Shell.Presentation, parts) { Number = 2 };
        satellite.ApplyStyle(stage.Theme.Pictures!.Pill, stage.Shell.States);
        satellite.Show();
        Settle();
        var surface = satellite.Surface.TransformToAncestor((Visual)satellite.Content).TransformBounds(new Rect(satellite.Surface.RenderSize));
        var there = satellite.PartsView.At(0);
        Require(Math.Abs(there.Place.X - (surface.Right - 60)) < 0.6 && Math.Abs(there.Place.Y - 6) < 0.6 && there.Opacity == 1 && satellite.ActualHeight >= 50, $"on another display the part is at {there.Place}, the pill at {surface}, the window {satellite.ActualHeight} high");
        Require(Descendants(satellite).OfType<TextBlock>().Any(t => t.IsVisible && t.Text == "Time is up"), "another display shows another line");
        satellite.Close();
        stage.Clear();
    }

    /// <summary>The parts and the open panel: the way there, the card they stand on and each reason to hide.</summary>
    static void PicturePanel(PictureStage stage)
    {
        var (w, shell) = (stage.Window, stage.Shell);
        double Card() => Descendants(w.TabHost).OfType<CardHost>().Select(c => NotchWindow.LayoutPoint(c, w.PanelLayer).Y).Min();
        bool Shows() => stage.Parts.At(0).Opacity > 0;
        void Open(string tab = "home") { shell.SelectTab(tab); shell.OpenPanel(); Settle(); Settle(); Require(shell.Mode == ShellMode.Expanded && w.Surface.ActualWidth == 720, "the panel is not open"); }
        void Close() { shell.ClosePanel(); Settle(); }

        stage.Wear(stage.Theme);
        Open();
        var (panel, at) = (stage.Surface, stage.Parts.At(0));
        Require(at.Opacity == 1 && Math.Abs(at.Place.X - (panel.Right - 180)) < 0.6 && Math.Abs(at.Place.Y - (Card() - 34)) < 0.6, $"in the panel the part is at {at.Place}, the card's edge at {Card()}");
        Require(w.RootElement.InputHitTest(new Point(at.Place.X + 22, at.Place.Y + 22)) == stage.Parts, "a part with a picture for the pointer on it does not take the pointer in the panel");
        // No part covers a card's controls: they are in its body, which shows nothing above its top, and that is further down than a part reaches.
        foreach (var card in Descendants(w.TabHost).OfType<CardHost>().Where(c => c.IsVisible))
        {
            var body = VisualTreeHelper.GetParent(VisualTreeHelper.GetParent((Visual)card.Content)) as Border;
            var below = body is null ? 0 : NotchWindow.LayoutPoint(body, w.PanelLayer).Y - NotchWindow.LayoutPoint(card, w.PanelLayer).Y;
            Require(body is { ClipToBounds: true } && below >= PictureTheme.MaxHang, $"a card's body begins {below} below its edge, where a part that hangs {PictureTheme.MaxHang} may cover its controls");
        }
        shell.SelectTab("other");
        Settle();
        Require(!Shows(), "the part stays on another tab");
        shell.SelectTab("home");
        Settle();
        Require(Shows(), "the part does not come back with Home");
        shell.IsEditMode = true;
        Settle();
        var edited = shell.IsEditMode && Shows();
        shell.IsEditMode = false;
        Settle();
        Require(!edited && Shows(), "the part stays while the cards are edited, or does not come back");
        var home = Descendants(w.TabHost).OfType<HomeView>().Single();
        home.ScrollToVerticalOffset(40);
        Settle();
        Require(home.VerticalOffset > 0 && !Shows(), "the part stays while Home is scrolled");
        home.ScrollToVerticalOffset(0);
        Settle();
        Require(Shows(), "the part does not come back at the top of Home");
        stage.Cards.SetVisible("two", false);
        stage.Cards.SetVisible("row3", false);
        for (var i = 4; i < 9; i++) stage.Cards.SetVisible("row" + i, false);
        Settle();
        var one = Descendants(w.TabHost).OfType<CardHost>().Single(c => c.IsVisible);
        Require(Shows() && stage.Parts.At(0).Place.X - stage.Surface.Left + 22 < NotchWindow.LayoutPoint(one, w.PanelLayer).X + one.ActualWidth, $"the part is not on the only card, but at {stage.Parts.At(0)}");
        stage.Cards.SetVisible("one", false);
        Settle();
        Require(!Shows(), "the part stands on no card");
        stage.Cards.SetVisible("one", true);
        stage.Cards.SetVisible("two", true);
        Settle();
        Require(Shows(), "the part does not come back with its card");
        Close();
        Require(Math.Abs(stage.Parts.At(0).Place.X - (stage.Surface.Right - 60)) < 0.6 && Shows(), "the part is not back on the pill");

        // Where it would be in the way of something it steps aside to the nearest free place. Only visible pixels count: these pictures are clear at their sides.
        var title = Descendants(w.TabHost).OfType<CardHost>().Single(c => c.Descriptor.Id == "two").TitleIn(w.PanelLayer);
        var tabs = NotchWindow.LayoutPoint(w.TabsArea, w.PanelLayer);
        var edge = Card();
        var actions = NotchWindow.LayoutPoint(w.PanelActions, w.PanelLayer);
        // Clear: 2 of 44 at each side, here with a width of 30.
        const int Wide = 30, Clear = 1;
        double? At(double x, int y, int width = Wide)
        {
            stage.WearPart(p => p with { Width = width, Panel = ((int)x - 720, y) });
            Open();
            double? got = Shows() ? stage.Parts.At(0).Place.X - stage.Surface.Left : null;
            Close();
            return got;
        }
        bool Near(double? got, double want) => got is { } x && Math.Abs(x - want) <= 1.6;
        Require(At(540, -34) == 540, "a part that is in nothing's way moves");
        var tabsRight = tabs.X + w.TabsArea.ActualWidth;
        Require(Near(At(tabs.X + 10, -34), tabs.X - Wide + Clear), $"left over the tabs at {tabs.X} to {tabsRight}, the part is at {At(tabs.X + 10, -34)}");
        Require(Near(At(tabsRight - 10, -34), tabsRight - Clear), $"right over the tabs, the part is at {At(tabsRight - 10, -34)}");
        Require(Near(At(719 - Wide, -34), actions.X - Wide + Clear), $"over the buttons at {actions.X}, the part is at {At(719 - Wide, -34)}");
        Require(Near(At(title.Right - 4, -20), title.Right - Clear) || title.Right > tabs.X - Wide, $"over the title that ends at {title.Right}, the part is at {At(title.Right - 4, -20)}");
        Require(At(540, -(int)(edge + 1)) is null, "a part is above the panel");
        Require(At(200, -34, 158) is { } wide && (wide + 158 - Clear * 5 <= tabs.X + 1.6 || wide >= tabsRight - Clear * 5 - 1.6), "a wide part is over the tabs");
        stage.WearPart(p => p with { Panel = null });
        Open();
        Require(!Shows(), "a part without a place in the panel shows there");
        Close();
        Require(Shows(), "a part without a place in the panel does not come back");

        // Inside a card: where the edge has no room, a part with `inside` stands inside a card of the first row on nothing the card shows,
        // keeps that place while it fits, and moves at once when something there would be covered.
        stage.Cards.SetVisible("row3", true);
        stage.Cards.SetVisible("row4", true);
        Settle();
        CardHost Host(string id) => Descendants(w.TabHost).OfType<CardHost>().Single(c => c.Descriptor.Id == id);
        Rect In(FrameworkElement e) => new(NotchWindow.LayoutPoint(e, w.PanelLayer), e.RenderSize);
        var (two, press) = (Host("two"), Descendants(Host("two")).OfType<Button>().Single());
        press.VerticalAlignment = VerticalAlignment.Top; // in the band where a part inside stands
        Open();
        var words = (TextBlock)Host("row3").Content;
        Require(two.ShowsIn(w.PanelLayer) is [var shown] && shown == In(press) && Host("row3").ShowsIn(w.PanelLayer) is [var ink] && Rect.Inflate(In(words), 2, 2).Contains(ink)
            && ink.Width > 20 && Host("row4").ShowsIn(w.PanelLayer).Count == 0, $"a card shows {string.Join(", ", two.ShowsIn(w.PanelLayer))}, not its button at {In(press)}, or its text or an empty body is wrong");
        Close();
        bool Overlap(Rect a, Rect b) => Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left) > 0.5 && Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top) > 0.5;
        Rect Seen() { var p = stage.Parts.At(0).Place; return new(p.X - stage.Surface.Left + 2, p.Y + 2, p.Width - 4, p.Height - 4); } // these pictures are clear at their sides
        stage.WearPart(p => p with { Panel = (540 - 720, -34), Inside = 6 });
        Open();
        Require(stage.Parts.At(0).Place.X - stage.Surface.Left == 540 && Math.Abs(stage.Parts.At(0).Place.Y - (edge - 34)) < 0.6, "a part with room on the edge stands inside a card");
        Close();
        var button = In(press);
        var wish = button.X + button.Width / 2 - 22;
        stage.WearPart(p => p with { Panel = ((int)wish - 720, -(int)(edge + 1)), Inside = 6 });
        Open();
        var inside = Seen();
        var holder = In(Descendants(w.TabHost).OfType<CardHost>().Single(c => c.IsVisible && In(c).Contains(new Point(inside.X + inside.Width / 2, inside.Y + 10))));
        Require(Shows() && Math.Abs(inside.Y - 2 - (holder.Top + 6)) < 0.6 && !Overlap(inside, button) && Math.Abs(inside.X - 2 - wish) <= button.Width / 2 + 22 + 1,
            $"with no room on the edge the part is at {inside} inside {holder}, the button at {button}, the wish {wish}");
        press.Visibility = Visibility.Collapsed;
        Close();
        Open();
        Require(Seen() == inside, $"inside a card the part does not keep its place: {Seen()}, not {inside}");
        press.Visibility = Visibility.Visible;
        press.HorizontalAlignment = HorizontalAlignment.Left;
        Settle();
        press.Margin = new Thickness(inside.X + inside.Width / 2 - In(press).X - press.ActualWidth / 2, 0, 0, 0);
        Settle();
        Settle();
        Require(Shows() && !Overlap(Seen(), In(press)) && Seen() != inside, $"the button came under the part inside a card at {In(press)} and it stays at {Seen()}");
        Close();
        press.ClearValue(FrameworkElement.MarginProperty);
        press.ClearValue(FrameworkElement.HorizontalAlignmentProperty);
        press.ClearValue(FrameworkElement.VerticalAlignmentProperty);
        stage.Cards.SetVisible("row3", false);
        stage.Cards.SetVisible("row4", false);
        stage.Wear(stage.Theme);
        Settle();

        // With motion: there and back with the panel, and one that stays behind is gone early.
        Motion.Refresh(userReduce: false);
        foreach (var moves in new[] { true, false })
        {
            stage.WearPart(p => moves ? p : p with { Panel = null });
            var (from, places) = (stage.Parts.At(0).Place, new List<(double Wide, Rect Place, double Opacity)>());
            void Watch(Func<bool> done)
            {
                places.Clear();
                var until = Environment.TickCount64 + 5000;
                do { Settle(); places.Add((w.Surface.ActualWidth, stage.Parts.At(0).Place, stage.Parts.At(0).Opacity)); Thread.Sleep(2); }
                while (!done() && Environment.TickCount64 < until);
            }
            shell.OpenPanel();
            Watch(() => w.Surface.ActualWidth == 720 && places.Count > 3 && places[^1].Place == places[^3].Place && places[^1].Wide == places[^3].Wide);
            var between = places.Where(p => p.Wide > stage.Surface.Width * 0.6 && p.Wide < 700).ToList();
            if (moves)
            {
                Require(Math.Abs(places[^1].Place.Y - (Card() - 34)) < 0.6 && places.All(p => p.Opacity == 1), "the part does not arrive on the card");
                Require(between.Count == 0 || between.All(p => p.Place.Y >= Math.Min(from.Y, places[^1].Place.Y) - 0.6 && p.Place.Y <= Math.Max(from.Y, places[^1].Place.Y) + 0.6), "the part leaves its way to the card");
            }
            else Require(places[^1].Opacity == 0 && between.All(p => p.Opacity < 0.5), "a part that stays behind does not fade with the pill's content");
            shell.ClosePanel();
            Watch(() => stage.Parts.At(0) == (from, 1.0));
            Require(stage.Parts.At(0) == (from, 1.0), $"closed again, the part is at {stage.Parts.At(0)}, not at {from}");
        }

        // A hover and a click on what hangs out open the panel.
        stage.Wear(stage.Theme);
        Motion.Refresh(userReduce: true);
        void Raise(RoutedEvent e) => stage.Parts.RaiseEvent(e == Mouse.MouseDownEvent || e == Mouse.MouseUpEvent
            ? new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = e } : new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = e });
        Raise(Mouse.MouseDownEvent);
        Raise(Mouse.MouseUpEvent);
        Settle();
        Require(shell.Mode == ShellMode.Expanded, "a click on a hanging part does not open the panel");
        Close();
        Raise(Mouse.MouseEnterEvent);
        var dwell = Environment.TickCount64 + 5000;
        while (shell.Mode != ShellMode.Expanded && Environment.TickCount64 < dwell) { Settle(); Thread.Sleep(2); }
        Require(shell.Mode == ShellMode.Expanded, "a hover on a hanging part does not open the panel");
        Raise(Mouse.MouseLeaveEvent);
        Close();

        // The drop screen takes the panel: no parts on it.
        Open();
        w.CoverPanel(true);
        Require(stage.Parts.Visibility == Visibility.Hidden, "the parts are on the drop screen");
        w.CoverPanel(false);
        Require(stage.Parts.Visibility == Visibility.Visible, "the parts do not come back after the drop screen");
        Close();
    }

    /// <summary>What wears a frame, the readable colors, and the plain look back.</summary>
    static void PictureFrames(PictureStage stage)
    {
        var w = stage.Window;
        stage.Shell.OpenPanel();
        Settle();
        FramedBorder Framed(string slot) => Descendants(w).OfType<FramedBorder>().First(b => b.Slot == slot && b.IsVisible);
        stage.Wear(stage.Theme);
        Require(Framed("card").IsFramed && !Framed("control").IsFramed, "a card has no frame, or a button has one the theme does not bring");
        Require(Color(Framed("control").Background) is not null, "a button without a frame has no plain look");
        ThemeManager.ContrastOverride = true;
        ThemeManager.RefreshTransparency();
        Settle();
        Require(!Framed("card").IsFramed && stage.Parts.Count == 1 && Color((Brush)w.FindResource("RimBrush")) == Color((Brush)w.FindResource("StrokeStrongBrush")), "a contrast theme keeps the frames, or takes the parts");
        ThemeManager.ContrastOverride = false;
        ThemeManager.RefreshTransparency();
        Settle();
        Require(Framed("card").IsFramed, "the frames do not come back after a contrast theme");
        // Cards and tabs tilt in edit mode: as one picture each, or lines show between the pieces of their frames.
        UIElement[] Tilting() => [.. stage.Cards.Hosts, .. w.TabStrip.Children.OfType<RadioButton>()];
        stage.Shell.IsEditMode = true;
        Settle();
        Require(stage.Shell.IsEditMode && Tilting() is { Length: > 2 } tilting && tilting.All(e => e.CacheMode is BitmapCache), "a card or a tab tilts piece by piece");
        TiltedPixels((BitmapCache)Tilting()[0].CacheMode);
        stage.Wear(null);
        Require(Tilting().All(e => e.CacheMode is null), "edit mode is drawn in another way with Default");
        stage.Wear(stage.Theme);
        stage.Shell.IsEditMode = false;
        Settle();
        Require(Tilting().All(e => e.CacheMode is null), "the cards stay pictures after edit mode");
        stage.Wear(null);
        Require(!Framed("card").IsFramed && Color(Framed("card").Background) == Color((Brush)w.FindResource("CardBrush")), "Default keeps a frame");

        // Text and the state colors on everything that can be behind them, for each valid file.
        foreach (var file in Directory.GetFiles(Fixture("pictures/valid")))
            foreach (var theme in ThemeCollection.Load(file, out _)!.Themes.Where(t => t.Pictures is not null))
            {
                stage.Wear(theme);
                foreach (var key in new[] { "TextPrimaryBrush", "TextSecondaryBrush", "TextTertiaryBrush", "AccentBrush", "DangerBrush", "SuccessBrush", "WarningBrush" })
                {
                    var color = ((SolidColorBrush)w.FindResource(key)).Color;
                    var least = theme.Pictures!.Surfaces.Min(s => ThemeManager.ContrastRatio(color, s));
                    Require(least >= 4.5, $"{Path.GetFileName(file)}: {key} has {least:0.00}:1");
                }
                theme.Pictures!.Release();
            }
        stage.Wear(null);
        stage.Shell.ClosePanel();
        Settle();
    }

    /// <summary>A frame of one plain color, tilted as in edit mode: inside it no pixel differs. Without the cache the lines between its pieces do.</summary>
    static void TiltedPixels(BitmapCache cache)
    {
        var plain = new byte[48 * 48 * 4];
        Array.Fill(plain, (byte)255);
        var picture = BitmapSource.Create(48, 48, 96, 96, PixelFormats.Pbgra32, null, plain, 48 * 4);
        picture.Freeze();
        var art = new FrameArt("card", new ThemeFrame("p", 2, 8, 8, 8, 8, false, false), picture);
        Require(Lines(null) > 100 && Lines(cache) == 0, $"a tilted card shows its pieces: {Lines(cache)} pixels, {Lines(null)} without the cache");

        int Lines(BitmapCache? mode)
        {
            var visual = new TiltedVisual(mode, 0.8);
            using (var dc = visual.RenderOpen()) art.Draw(dc, new Size(200, 100), FrameFace.Rest, new DpiScale(1, 1));
            var target = new RenderTargetBitmap(200, 100, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            var bytes = new byte[200 * 100 * 4];
            target.CopyPixels(bytes, 200 * 4, 0);
            var count = 0;
            for (var y = 4; y < 96; y++)
                for (var x = 4; x < 196; x++)
                    if (bytes[(y * 200 + x) * 4 + 3] < 254) count++;
            return count;
        }
    }

    sealed class TiltedVisual : DrawingVisual
    {
        public TiltedVisual(CacheMode? cache, double angle) => (VisualCacheMode, VisualTransform) = (cache, new RotateTransform(angle, 100, 50));
    }

    /// <summary>The nine pieces, drawn: sizes, scales, whole repeats, small elements, and the pointer.</summary>
    static void FramePixels()
    {
        // 12 x 12 pixels with slices of 4 at scale 1: nine colors, and the middle column has a light line at its left side.
        const int Side = 12, Slice = 4;
        static Color Piece(int x, int y) => System.Windows.Media.Color.FromRgb((byte)(40 + 60 * x), (byte)(40 + 60 * y), 100);
        var pixels = new byte[Side * Side * 4];
        for (var y = 0; y < Side; y++)
            for (var x = 0; x < Side; x++)
            {
                var c = x == Slice && y / Slice == 1 ? Colors.White : Piece(x / Slice, y / Slice);
                (pixels[(y * Side + x) * 4], pixels[(y * Side + x) * 4 + 1], pixels[(y * Side + x) * 4 + 2], pixels[(y * Side + x) * 4 + 3]) = (c.B, c.G, c.R, 255);
            }
        var picture = BitmapSource.Create(Side, Side, 96, 96, PixelFormats.Pbgra32, null, pixels, Side * 4);
        picture.Freeze();

        foreach (var scale in new[] { 1.0, 1.25, 1.5, 2.0 })
            foreach (var (width, height) in new[] { (40.0, 30.0), (33.0, 21.0), (12.0, 12.0), (6.0, 5.0), (120.0, 9.0) })
                foreach (var repeat in new[] { false, true })
                {
                    var art = new FrameArt("control", new ThemeFrame("p", 1, Slice, Slice, Slice, Slice, repeat, false), picture);
                    var what = $"{width} x {height} at {scale}{(repeat ? ", repeated" : "")}";
                    Color[,] Drawn(FrameFace face)
                    {
                        var visual = new DrawingVisual();
                        using (var dc = visual.RenderOpen()) art.Draw(dc, new Size(width, height), face, new DpiScale(scale, scale));
                        int wide = (int)Math.Ceiling(width * scale), high = (int)Math.Ceiling(height * scale);
                        var target = new RenderTargetBitmap(wide, high, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                        target.Render(visual);
                        var bytes = new byte[wide * high * 4];
                        target.CopyPixels(bytes, wide * 4, 0);
                        var result = new Color[wide, high];
                        for (var y = 0; y < high; y++)
                            for (var x = 0; x < wide; x++)
                                result[x, y] = System.Windows.Media.Color.FromArgb(bytes[(y * wide + x) * 4 + 3], bytes[(y * wide + x) * 4 + 2], bytes[(y * wide + x) * 4 + 1], bytes[(y * wide + x) * 4]);
                        return result;
                    }
                    var shown = Drawn(FrameFace.Rest);
                    int right = (int)(width * scale) - 1, bottom = (int)(height * scale) - 1; // the last whole pixels
                    foreach (var (x, y, want) in new[] { (0, 0, Piece(0, 0)), (right, 0, Piece(2, 0)), (0, bottom, Piece(0, 2)), (right, bottom, Piece(2, 2)) })
                        Require(Near(shown[x, y], want), $"{what}: the corner {x}, {y} is {shown[x, y]}, not {want}");
                    for (var y = 0; y <= bottom; y++)
                        for (var x = 0; x <= right; x++)
                            Require(shown[x, y].A == 255, $"{what}: a gap at {x}, {y}");
                    // The corner keeps its size, whatever the element's. Where the slices do not fit it is smaller, and still as wide as high.
                    var fit = Math.Min(1, Math.Min(width, height) / (2 * Slice));
                    var corner = (int)Math.Round(Slice * fit * scale, MidpointRounding.AwayFromZero);
                    Require(Near(shown[corner - 1, 0], Piece(0, 0)) && !Near(shown[corner, 0], Piece(0, 0)), $"{what}: the corner is not {corner} pixels wide");
                    Require(Near(shown[0, corner - 1], Piece(0, 0)) && !Near(shown[0, corner], Piece(0, 0)), $"{what}: the corner is not {corner} pixels high");
                    if (width < 2 * Slice + 1 || height < 2 * Slice + 1) continue;
                    // Whole copies: as many light lines as fit, and one when it is stretched.
                    var (lines, light, middle) = (0, false, (bottom + 1) / 2);
                    for (var x = corner; x <= right - corner; x++)
                    {
                        var now = shown[x, middle].B > 160;
                        if (now && !light) lines++;
                        light = now;
                    }
                    var copies = repeat ? Math.Max(1, (int)Math.Round((width - 2 * Slice) / Slice, MidpointRounding.AwayFromZero)) : 1;
                    Require(lines == copies, $"{what}: {lines} copies, not {copies}");

                    static Color Mixed(Color c, byte to, double t) => System.Windows.Media.Color.FromRgb((byte)Math.Round(c.R + (to - c.R) * t), (byte)Math.Round(c.G + (to - c.G) * t), (byte)Math.Round(c.B + (to - c.B) * t));
                    Require(Near(Drawn(FrameFace.Hover)[0, 0], Mixed(Piece(0, 0), 255, 0.08)) && Near(Drawn(FrameFace.Pressed)[0, 0], Mixed(Piece(0, 0), 0, 0.10)), $"{what}: the pointer changes the picture in another way");
                }

        static bool Near(Color a, Color b) => a.A == b.A && Math.Abs(a.R - b.R) <= 2 && Math.Abs(a.G - b.G) <= 2 && Math.Abs(a.B - b.B) <= 2;
    }

    /// <summary>The tile in Settings: the theme's colors with its part on the card, its name, and no Export.</summary>
    static void PictureTile(string dir)
    {
        var styles = new SurfaceStyles(new GeneralSettings(), ThemeManager.SetStyle, dir);
        Require(styles.Import(Fixture(Blocks)) is null, "the example was refused");
        var host = Show(new StackPanel { Children = { new StylePicker(styles) } }, 700);
        FrameworkElement? Part(string id) => Descendants(host).FirstOrDefault(e => AutomationProperties.GetAutomationId(e) == id && e.IsVisible);
        var tile = Part("style-pack-1") ?? throw new InvalidOperationException("the collection has no tile");
        Require(UIElementAutomationPeer.CreatePeerForElement(tile).GetName() == "Blocks, custom" && Part("style-export") is null, "the tile has another name, or a picture theme can be exported");
        var image = Descendants(tile).OfType<Image>().Single();
        Require(image.Source is BitmapSource { PixelWidth: 32, PixelHeight: 32 } && image.RenderSize == new Size(16, 16), $"the part in the tile is {image.RenderSize}");
        Require(!Descendants(Part("style-midnight")!).OfType<Image>().Any(), "another tile has a part");
        host.Close();
    }
}
