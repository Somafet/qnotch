using System.Net.Http;
using System.Text.Json;
using QNotch.Core;
using QNotch.Modules;
using QNotch.Modules.Notifications;
using QNotch.Shell;
using QNotch.Shell.Onboarding;
using QNotch.Shell.Settings;

if (args.Contains("--analytics-idle-measure")) { AnalyticsChecks.Measure(); return 0; }

// The checks compare English text: load the English catalog, as a diagnostics run does.
QNotch.Core.L.Init(null, "en");
// Liquid glass on its own (spec/themes.md, Liquid glass (Windows), Checks). None of these captures the screen.
if (args is ["--liquid-checks", ..]) return LiquidChecks.Alone(software: args.Contains("--software"));
if (args is ["--check-theme", var theme]) return ThemeChecks.CheckTheme(System.IO.Path.GetFullPath(theme));
if (args is ["--picture-themes"])
{
    ThemeChecks.PictureFiles();
    ThemeChecks.PictureImport();
    ThemeChecks.PictureStates();
    LiquidEvidence.OnThread(ThemeChecks.PicturesAlone);
    Console.WriteLine("PASS picture themes: the shared files, importing, the states, the line, the parts, the panel and the frames");
    return 0;
}
if (args is ["--drop-screen"])
{
    LiquidEvidence.OnThread(DropChecks.Scrolling);
    Console.WriteLine("PASS the drop screen scrolls at its edges");
    return 0;
}
if (args is ["--foreign-colors"])
{
    LiquidEvidence.OnThread(ForeignColorChecks.Run);
    Console.WriteLine("PASS colors from elsewhere: Terminal text and plain app icons can be read on light and dark");
    return 0;
}
if (args is ["--in-use"])
{
    LiquidEvidence.OnThread(ThemeChecks.InUse);
    Console.WriteLine("PASS the in-use dot: which sessions light it, without the Agents module, and its place in both usage views");
    return 0;
}
if (args is ["--notch-motion"])
{
    NotchMotionChecks.Clock();
    LiquidEvidence.OnThread(NotchMotionChecks.Styles);
    Console.WriteLine("PASS every style moves by the same frame clock, drawn by the graphics card where there is one, with nothing left at rest and no capture");
    return 0;
}
if (args is ["--liquid-motion", ..]) return LiquidMotion.Run(args);
if (args is ["--liquid-window"]) return LiquidWindowRun.Run();
if (args is ["--liquid-capture-setup"]) return LiquidWindowRun.CaptureSetup();
if (args is ["--liquid-evidence", var looks, "--looks"]) return LiquidEvidence.Looks(System.IO.Path.GetFullPath(looks));
if (args is ["--liquid-evidence", var folder]) return LiquidEvidence.Run(System.IO.Path.GetFullPath(folder));
if (args.Contains("--devices-idle")) { DeviceSyncChecks.MeasureIdle(); return 0; }

var tests = new List<(string Name, Action Run)>
{
    ("Consumer CLI contracts, synthetic quota/transcripts, bounded pipes and WPF-free clients", ConsumerChecks.Run),
    ("Analytics privacy, consent, bounded delivery, retries and identity", AnalyticsChecks.Run),
    ("Welcome tour Weather row: search and place choice record with the onboarding surface, once", AnalyticsChecks.TourWeather),
    ("Terminal defaults, local opt-in, bounded VT screen and input encoding", TerminalChecks.Deterministic),
    ("Taildrop LocalAPI parsing, escaped paths, safe inbox names and set-if-changed state", TaildropChecks.Deterministic),
    ("Agent hooks: Claude Code exec form, the shell form still ours, another copy, the user's own hooks, and waiting or receiving text", AgentChecks.Run),
    ("Agents: what a session is doing and the step of its plan, from hook input to the row (spec/agents.md)", AgentActivityChecks.Run),
    ("T3 Code sessions: live threads, those seen before and those a hook reported, not the finished rest", IdleChecks.T3),
    ("Collapsed network rates read the same interfaces as an open panel", IdleChecks.Network),
    ("Title bar location hook: own moves at once, other events pause it, a move in the pause still counts", IdleChecks.LocationHook),
    ("Cached pill text follows a theme switch: the inherited color changes the drawn line", IdleChecks.TextColor),
    ("Swipe between tabs: the axis, the threshold, one switch per gesture, its end, and both ends of the strip", SwipeChecks.Run),
    ("Drop screen targets: File tray and Taildrop tiles, and the reasons a tile is off", DropChecks.Run),
    ("Headphones: the AirPods broadcast parser against every shared fixture case", HeadphonesChecks.Parser),
    ("Headphones: which broadcast counts (signal, paired model, the strongest sender of a model in 10 s)", HeadphonesChecks.Gate),
    ("Headphones: peek and card text, unknown and stale levels, settings and catalog", HeadphonesChecks.Text),
    ("AI usage pace: every example of the contract on both views, the limits of a forecast, and no line without a reading", PaceChecks.Run),
    ("Themes: every shared fixture, the built-in files, canonical text and round trips", ThemeChecks.Files),
    ("Themes: import, export and choosing apply, save and record once; a failure changes nothing; the next start", ThemeChecks.Selection),
    ("Themes: a collection installs and selects its first theme, leaves Custom, refuses as a whole, exports one theme, and the next start", ThemeChecks.Collections),
    ("Picture themes: every shared fixture with its error and its place, and the size limits", ThemeChecks.PictureFiles),
    ("Picture themes: an import installs the picked bytes or changes nothing, what a start reads, and a damaged picture", ThemeChecks.PictureImport),
    ("Picture themes: when the battery is low and the processor busy", ThemeChecks.PictureStates),
    ("Motion: the notch's frame clock at 30 to 240 Hz, after a slow first layout and turned around", NotchMotionChecks.Clock),
    ("Liquid glass: the lens, the glass's shapes, readable colors, never on by default, by an import or a setup code, the old switch, what Settings says, and no way to keep a picture of the screen", LiquidChecks.Rules),
    ("Themes: general.json without or with a wrong style, and setup codes leave the style alone", ThemeChecks.Storage),
    ("Render-and-exit runs: the imported style and collection stay private without --style custom or pack-N, the drop screen is in its picture, refused options leave nothing behind", DiagnosticsChecks.Run),
    ("Small and Medium bodies fit live, empty, loading and error states; pressed buttons shrink only with motion; segment views and satellites can be thrown away; settings sliders record one action per drag; the style picker, what a style recolors, picture themes and the glass light; the drop screen scrolls at its edges; Terminal colors and plain app icons can be read on light and dark", CardRenderingChecks.Run),
    ("Battery peeks: starting points, power source changes, thresholds once per discharge and the switches", () =>
    {
        // spec/battery-peeks.md, When peeks fire.
        var rule = new QNotch.Modules.Stats.BatteryPeekRule();
        QNotch.Modules.Stats.BatteryPeek Next(int level, bool? external, bool charging = false, bool power = true, bool low = true, bool battery = true) =>
            rule.Next(new QNotch.Modules.Stats.BatteryReading(battery, level, external, charging), power, low);
        const QNotch.Modules.Stats.BatteryPeek None = QNotch.Modules.Stats.BatteryPeek.None;
        Require(Next(15, false) == None);                                                  // a starting point shows nothing; 20% counts as shown
        Require(Next(12, false) == None && Next(10, false) == QNotch.Modules.Stats.BatteryPeek.Low10 && Next(5, false) == None);
        Require(Next(5, true, charging: true) == QNotch.Modules.Stats.BatteryPeek.Charging);
        Require(Next(100, true) == None);                                                  // charging alone changing shows nothing
        Require(Next(100, false) == QNotch.Modules.Stats.BatteryPeek.OnBattery);
        Require(Next(21, false) == None && Next(20, false) == QNotch.Modules.Stats.BatteryPeek.Low20 && Next(19, false) == None);
        Require(Next(8, false) == QNotch.Modules.Stats.BatteryPeek.Low10);                 // a jump past both thresholds warns once
        Require(Next(8, true) == None && rule.Pending);                                    // not charging yet below 95%: wait one reading
        Require(Next(8, true) == QNotch.Modules.Stats.BatteryPeek.PluggedIn && !rule.Pending);  // still not charging: Plugged in
        Require(Next(8, null) == None && Next(8, true) == None);                           // an unknown power source changes nothing
        Require(Next(8, false) == QNotch.Modules.Stats.BatteryPeek.OnBattery);
        Require(Next(8, true) == None && Next(8, true, charging: true) == QNotch.Modules.Stats.BatteryPeek.Charging);  // the charging bit came late
        Require(Next(9, false) == QNotch.Modules.Stats.BatteryPeek.OnBattery);
        Require(Next(9, true) == None && Next(9, false) == None && !rule.Pending);         // a brief contact shows nothing
        Require(Next(9, true, charging: true) == QNotch.Modules.Stats.BatteryPeek.Charging);
        Require(Next(100, false) == QNotch.Modules.Stats.BatteryPeek.OnBattery && Next(98, true) == QNotch.Modules.Stats.BatteryPeek.PluggedIn);  // full: no wait
        rule.Restart();
        Require(Next(50, true) == None && Next(50, false) == QNotch.Modules.Stats.BatteryPeek.OnBattery);
        Require(Next(18, false) == QNotch.Modules.Stats.BatteryPeek.Low20);
        Require(Next(18, true, power: false) == None && Next(18, false, power: false) == None);  // the switch only hides the peek
        Require(Next(15, false, low: false) == None && Next(9, false, low: false) == None && Next(5, false) == None);
        Require(Next(50, false, battery: false) == None && Next(50, true) == None);        // no battery: the next reading starts over
        Require(QNotch.Modules.Stats.BatteryPeekRule.Look(QNotch.Modules.Stats.BatteryPeek.Charging, 80).Text == "Charging · 80%");
        Require(QNotch.Modules.Stats.BatteryPeekRule.Look(QNotch.Modules.Stats.BatteryPeek.Low10, 10) is { Text: "Battery low · 10%", Brush: "DangerBrush" });
    }),
    ("GPU busy share from engine running times: a negative count, a wrap, a reset and a count past the time between readings", () =>
    {
        // An RTX 4070 Ti SUPER's 3D engine read 0xFFFFFFFD2D6A5E7D and counted up: only the change counts.
        const long Negative = unchecked((long)0xFFFFFFFD2D6A5E7DUL);
        static bool Near(double? v, double want) => v is { } x && Math.Abs(x - want) < 1e-9;
        Require(Near(QNotch.Modules.Stats.GpuSampler.Busy(Negative, Negative + 1_850_000, 1.0), 18.5));
        Require(Near(QNotch.Modules.Stats.GpuSampler.Busy(Negative, Negative, 5.0), 0));                        // idle
        Require(Near(QNotch.Modules.Stats.GpuSampler.Busy(long.MaxValue - 10, unchecked(long.MaxValue + 990), 1.0), 0.01));  // wraps
        Require(QNotch.Modules.Stats.GpuSampler.Busy(30_000_000, Negative, 1.0) is null);                         // went back: reset
        Require(QNotch.Modules.Stats.GpuSampler.Busy(0, 25_000_000, 1.0) is null);                                // 2.5 s in 1 s: reset
        Require(Near(QNotch.Modules.Stats.GpuSampler.Busy(0, 10_500_000, 1.0), 100));                             // a little over: full
        Require(QNotch.Modules.Stats.GpuSampler.Busy(0, 1, 0) is null);
    }),
    ("Devices sync coordinator preserves conflicts, suppresses clipboard echoes and restores its journal", DeviceSyncChecks.Run),
    ("Home sizes preserve defaults, reject unsupported choices and survive reload", () =>
    {
        var cards = new Registry<CardDescriptor>();
        cards.Register(new("small", "Small only", 1, () => null!));
        cards.Register(new("wide", "Resizable", 2, () => null!, DefaultSize: CardSize.Medium));
        var gs = new GeneralSettings { CardSizes = new() { ["disabled"] = "Small", ["future"] = "Large" } };
        var layout = new CardLayout(cards, gs);
        var changes = 0;
        layout.Changed += () => changes++;
        Require(layout.SizeOf("wide") == CardSize.Medium && layout.SizeOf("small") == CardSize.Small);
        layout.SetSize("small", CardSize.Medium);
        layout.SetSize("wide", (CardSize)99);
        layout.SetSize("missing", CardSize.Small);
        Require(changes == 0);
        layout.SetSize("wide", CardSize.Small);
        layout.SetVisible("wide", false);
        var loaded = JsonSerializer.Deserialize<GeneralSettings>(JsonSerializer.Serialize(gs, SettingsStore.Json), SettingsStore.Json)!;
        var restored = new CardLayout(cards, loaded);
        Require(restored.SizeOf("wide") == CardSize.Small && !restored.IsVisible("wide"));
        Require(loaded.CardSizes["disabled"] == "Small" && loaded.CardSizes["future"] == "Large");
        cards.Register(new("disabled", "Enabled again", 3, () => null!, DefaultSize: CardSize.Medium));
        Require(restored.SizeOf("disabled") == CardSize.Small);
        restored.SetVisible("wide", true);
        restored.SetSize("wide", CardSize.Medium);
        Require(restored.SizeOf("wide") == CardSize.Medium);
        loaded.CardSizes["wide"] = "Large";
        loaded.CardSizes["small"] = "Medium";
        Require(restored.SizeOf("wide") == CardSize.Medium && restored.SizeOf("small") == CardSize.Small);
        Require(cards.Items.All(c => c.SupportedSizes.Contains(CardSize.Small)));
        Require(SetupCode.ShellSections.Single(s => s.Id == "general").Shared.Fields.Contains("CardSizes"));
    }),
    ("Open on travels in setup codes by its enum name, as Mac codes write it", OpenOnSetupCode),
    ("card resize records one action per changed resize, not per drag update", () =>
    {
        var cards = new Registry<CardDescriptor>();
        cards.Register(new("wide", "Resizable", 1, () => null!, DefaultSize: CardSize.Medium));
        var layout = new CardLayout(cards, new GeneralSettings());
        using var analytics = new Analytics("phc_test", new Uri("https://example.invalid/batch/"), () => true,
            () => ("distinct", "install", "anonymous"), new HttpClient(), false);
        var previous = Analytics.Current;
        Analytics.Current = analytics;
        try
        {
            // Drag: many pointer updates across sizes, then completion records once.
            foreach (var size in new[] { CardSize.Small, CardSize.Small, CardSize.Medium, CardSize.Medium, CardSize.Small })
                layout.SetSize("wide", size, track: false);
            Require(analytics.Buffered == 0);
            layout.EndResize("wide", CardSize.Medium, canceled: false);
            Require(analytics.Buffered == 1 && layout.SizeOf("wide") == CardSize.Small);
            // Unchanged drag (back to its start size) and canceled drag record nothing; cancel restores the start size.
            layout.SetSize("wide", CardSize.Medium, track: false);
            layout.SetSize("wide", CardSize.Small, track: false);
            layout.EndResize("wide", CardSize.Small, canceled: false);
            layout.SetSize("wide", CardSize.Medium, track: false);
            layout.EndResize("wide", CardSize.Small, canceled: true);
            Require(analytics.Buffered == 1 && layout.SizeOf("wide") == CardSize.Small);
            // Keyboard and UI Automation: one action per change, none when the size cannot change.
            layout.SetSize("wide", CardSize.Medium);
            layout.SetSize("wide", CardSize.Medium);
            layout.SetSize("wide", (CardSize)99);
            Require(analytics.Buffered == 2);
        }
        finally { Analytics.Current = previous; }
    }),
    ("notification manual mute persists locally outside setup codes", () =>
    {
        Require(!new NotificationLocalSettings().Muted);
        var local = JsonSerializer.Deserialize<NotificationLocalSettings>(JsonSerializer.Serialize(new NotificationLocalSettings { Muted = true }, SettingsStore.Json), SettingsStore.Json)!;
        Require(local.Muted);
        Require(!SetupCode.All(ModuleList.All).Any(s => s.Id == "notifications.local"));
        Require(!ModuleList.All.Single(m => m.Id == "notifications").Shared!.Fields.Contains("Muted"));
    }),
    ("presentation round trip keeps unknown ids and Home recovery", () =>
    {
        var p = new WindowsPresentationSettings();
        p.SetTab("media", false);
        p.SetTab("home", false);
        p.SetSegments(["agents.pill", "future.pill"], false);
        var loaded = JsonSerializer.Deserialize<WindowsPresentationSettings>(JsonSerializer.Serialize(p, SettingsStore.Json), SettingsStore.Json)!;
        Require(!loaded.TabVisible("media") && loaded.TabVisible("home") && loaded.TabVisible("future"));
        Require(!loaded.SegmentVisible("future.pill"));
        loaded.SetTab("media", true);
        Require(loaded.TabVisible("media"));
        Require(!SetupCode.All(ModuleList.All).Any(s => s.Id == "windows-presentation"));
    }),
    ("hidden and disabled cards retain saved positions", () =>
    {
        var cards = new Registry<CardDescriptor>();
        var gs = new GeneralSettings { CardOrder = ["disabled", "b", "a"] };
        cards.Register(new("a", "A", 1, () => null!));
        cards.Register(new("b", "B", 2, () => null!));
        var layout = new CardLayout(cards, gs);
        layout.SetVisible("b", false);
        Require(layout.Visible.Select(c => c.Id).SequenceEqual(["a"]));
        layout.Move("a", "b");
        Require(gs.CardOrder.SequenceEqual(["disabled", "a", "b"]));
        cards.Register(new("disabled", "Disabled", 0, () => null!));
        layout.SetVisible("b", true);
        Require(layout.Visible.Select(c => c.Id).SequenceEqual(["disabled", "a", "b"]));
    }),
    ("welcome Search switch writes the existing restart contract", () =>
    {
        var gs = new GeneralSettings();
        var c = new TourChoices(TourMode.FirstRun, gs, ModuleList.All.Select(m => m.Id));
        c.SetOn("search", false);
        c.Apply(gs, TourEnd.Skipped);
        Require(gs.DisabledModules.Contains("search"));
        Require(ModuleList.All.Single(m => m.Id == "search").Create is not null);
        Require(ModuleList.TourGroups.Count(g => g.Ids.Contains("search")) == 1);
    }),
};
var failures = 0;
foreach (var (name, run) in tests)
{
    try { run(); Console.WriteLine("PASS " + name); }
    catch (Exception ex) { failures++; Console.Error.WriteLine("FAIL " + name + ": " + ex); }
}
if (args.Contains("--conpty"))
{
    try { await TerminalChecks.ConPty(); }
    catch (Exception ex) { failures++; Console.Error.WriteLine("FAIL real ConPTY: " + ex); }
}
if (args.Contains("--taildrop-live"))
{
    try { await TaildropChecks.Live(); }
    catch (Exception ex) { failures++; Console.Error.WriteLine("FAIL Taildrop live: " + ex); }
}
return failures == 0 ? 0 : 1;

static void Require(bool condition) { if (!condition) throw new InvalidOperationException("assertion failed"); }

static void OpenOnSetupCode()
{
    var general = new[] { SetupCode.ShellSections.Single(s => s.Id == "general") };
    Require(new GeneralSettings().OpenOn == PanelOpenTrigger.Hover && general[0].Shared.Fields.Contains("OpenOn"));
    static string Code(string json)
    {
        using var packed = new System.IO.MemoryStream();
        using (var z = new System.IO.Compression.DeflateStream(packed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
            z.Write(System.Text.Encoding.UTF8.GetBytes(json));
        return "qnotch-setup-1:" + System.Buffers.Text.Base64Url.EncodeToString(packed.ToArray());
    }
    string? OpenOn(SetupCode.Plan? plan) => plan is null ? null : JsonDocument.Parse(plan.Files["general"]).RootElement.GetProperty("OpenOn").GetString();
    var store = new SettingsStore { ReadOnly = true };
    store.Get<GeneralSettings>("general").OpenOn = PanelOpenTrigger.Click;
    Require(OpenOn(SetupCode.Read(SetupCode.Export(store, general), new SettingsStore { ReadOnly = true }, general, out _)) == "Click");
    Require(OpenOn(SetupCode.Read(Code("""{"general":{"OpenOn":"Click"}}"""), new SettingsStore { ReadOnly = true }, general, out _)) == "Click");
    Require(SetupCode.Read(Code("""{"general":{"OpenOn":1}}"""), new SettingsStore { ReadOnly = true }, general, out var error) is null && error.Contains("cannot use"));
}
