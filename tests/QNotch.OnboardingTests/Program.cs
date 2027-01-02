using System.Net.Http;
using QNotch.Core;
using QNotch.Modules;
using QNotch.Modules.Github;
using QNotch.Shell.Onboarding;
using QNotch.Shell.Settings;
using static QNotch.Modules.Github.GithubOAuth;

// The checks compare English text: load the English catalog, as a diagnostics run does.
QNotch.Core.L.Init(null, "en");

// Welcome tour checks (spec/onboarding.md, Verification): the show/no-show decision, DisabledModules from the feature choices, what a finished
// or skipped tour writes, and the GitHub device flow against canned responses. No window, no network, no settings files.
var failures = 0;
var checks = 0;

// ---------- when it shows ----------

await Test("fresh install shows the tour", () =>
{
    Assert(FirstRun.Decide(settingsExist: false, onboardingDone: false, diagnostic: false) == TourStart.Show);
    return Task.CompletedTask;
});
await Test("existing settings without the flag mark it done silently", () =>
{
    Assert(FirstRun.Decide(settingsExist: true, onboardingDone: false, diagnostic: false) == TourStart.MarkDone);
    return Task.CompletedTask;
});
await Test("flag set: nothing", () =>
{
    Assert(FirstRun.Decide(settingsExist: true, onboardingDone: true, diagnostic: false) == TourStart.None);
    // A flag in a file is never ignored, and a missing file always wins over a stale in-memory value.
    Assert(FirstRun.Decide(settingsExist: false, onboardingDone: true, diagnostic: false) == TourStart.Show);
    return Task.CompletedTask;
});
await Test("diagnostic runs never show it", () =>
{
    foreach (var exists in new[] { false, true })
        foreach (var done in new[] { false, true })
            Assert(FirstRun.Decide(exists, done, diagnostic: true) == TourStart.None);
    return Task.CompletedTask;
});
await Test("on demand: features are read-only, first run: editable", () =>
{
    var gs = new GeneralSettings { DisabledModules = ["note"] };
    var onDemand = new TourChoices(TourMode.OnDemand, gs, Ids(), DefaultOff());
    Assert(!onDemand.FeaturesEditable);
    onDemand.SetOn("note", true);
    onDemand.SetOn("media", false);
    Assert(!onDemand.IsOn("note") && onDemand.IsOn("media"));
    onDemand.Apply(gs, TourEnd.Finished);
    Assert(gs.DisabledModules.SequenceEqual(["note"]));
    Assert(new TourChoices(TourMode.FirstRun, new GeneralSettings(), Ids(), DefaultOff()).FeaturesEditable);
    return Task.CompletedTask;
});
await Test("OnboardingDone is never in a setup code", () =>
{
    var general = SetupCode.ShellSections.Single(s => s.Id == "general");
    Assert(!general.Shared.Fields.Any(f => f.StartsWith(nameof(GeneralSettings.OnboardingDone), StringComparison.OrdinalIgnoreCase)));
    Assert(typeof(GeneralSettings).GetProperty(nameof(GeneralSettings.OnboardingDone)) is not null);
    return Task.CompletedTask;
});

// ---------- the first-week quit question (spec/analytics.md, Quit question) ----------

await Test("the first-run date and the asked flag are never in a setup code", () =>
{
    var shared = SetupCode.ShellSections.SelectMany(s => s.Shared.Fields).ToList();
    foreach (var name in new[] { nameof(GeneralSettings.FirstRunAt), nameof(GeneralSettings.QuitQuestionAsked) })
    {
        Assert(typeof(GeneralSettings).GetProperty(name) is not null);
        Assert(!shared.Any(f => f.StartsWith(name, StringComparison.OrdinalIgnoreCase)));
    }
    var gs = new GeneralSettings();
    Assert(gs.FirstRunAt is null && !gs.QuitQuestionAsked); // an existing install has neither, so it is never asked
    return Task.CompletedTask;
});
await Test("quit question decision table", () =>
{
    var first = new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
    bool Ask(DateTimeOffset? firstRun = null, bool asked = false, bool analytics = true, bool normal = true, bool game = false, double days = 0.004) =>
        QuitQuestion.ShouldAsk(firstRun ?? first, asked, analytics, normal, game, first.AddDays(days));
    Assert(Ask());                                                           // six minutes in
    Assert(Ask(days: 6.999));                                                // still inside the week
    Assert(!Ask(days: 7));                                                   // the boundary is outside: "less than 7 days"
    Assert(!Ask(days: 30));
    Assert(!Ask(asked: true));                                               // once only
    Assert(!Ask(analytics: false));                                          // preference or environment off, or no delivery configured
    Assert(!Ask(normal: false));                                             // --snapshot, --smoke-test, --measure, --debug-control, read-only
    Assert(!Ask(game: true));                                                // game bar
    Assert(!QuitQuestion.ShouldAsk(null, false, true, true, false, first));  // no first-run date: an install from before this
    Assert(!Ask(days: -0.5));                                                // the clock moved back past the recorded date
    Assert(Ask(days: 0));                                                    // the same instant is not "earlier"
    return Task.CompletedTask;
});
await Test("quit question answers: six fixed ids plus skip", () =>
{
    Assert(QuitQuestion.Answers.Select(a => a.Target).SequenceEqual(
        ["quit_in_the_way", "quit_not_useful", "quit_missing_feature", "quit_not_working", "quit_just_trying", "quit_back_later"]));
    Assert(QuitQuestion.Skipped == "quit_skipped" && QuitQuestion.Targets.Count() == 7);
    Assert(QuitQuestion.Answers.All(a => a.Label.Length is > 0 and <= 40 && !a.Label.Contains('—')));
    Assert(QuitQuestion.Answers.Any(a => a.Target == QuitQuestion.MissingFeature));
    return Task.CompletedTask;
});
await Test("quit question feedback is cleaned", () =>
{
    Assert(QuitQuestion.CleanFeedback(null) is null && QuitQuestion.CleanFeedback("") is null && QuitQuestion.CleanFeedback(" \t\r\n\u0007 ") is null);
    Assert(QuitQuestion.CleanFeedback("  calendar\r\n\tsync  ") == "calendar sync");
    Assert(QuitQuestion.CleanFeedback("a\u0000\u001Fb") == "a b");
    var longText = new string('x', 500);
    Assert(QuitQuestion.CleanFeedback(longText)!.Length == QuitQuestion.FeedbackMaxLength);
    Assert(QuitQuestion.CleanFeedback(new string('x', 199) + "😀")!.Length == 199);          // never half a surrogate pair
    Assert(QuitQuestion.CleanFeedback(new string('x', 198) + "😀") == new string('x', 198) + "😀");
    Assert(QuitQuestion.CleanFeedback(new string('x', 200) + "   y")!.Length == 200);        // a trailing gap is never sent
    Assert(QuitQuestion.CleanFeedback(new string('x', 199) + " y") == new string('x', 199));
    return Task.CompletedTask;
});

await Test("quit question fixes: only what is not in effect yet, and applying one changes just that setting", () =>
{
    string Offered(GeneralSettings gs) => string.Join(",", QuitQuestion.Fixes(gs).Select(f => f.Id));
    Assert(Offered(new()) == "thin_line,open_on_click", Offered(new()));
    Assert(Offered(new() { MakeRoomForTabs = false }) == "thin_line,make_room_for_tabs,open_on_click");
    Assert(Offered(new() { ThinLine = true, MakeRoomForTabs = false }) == "open_on_click");                    // the thin line leaves it nothing to do
    Assert(Offered(new() { ThinLine = true, OpenOn = PanelOpenTrigger.Click }) == "");                         // no cards left: ask for feedback alone
    Assert(QuitQuestion.Fixes(new() { MakeRoomForTabs = false }).All(f => f.Label.Length is > 0 and <= 40 && f.Hint.Length > 0));
    var gs = new GeneralSettings();
    Assert(QuitQuestion.ApplyFix(gs, "thin_line") && gs is { ThinLine: true, MakeRoomForTabs: true, OpenOn: PanelOpenTrigger.Hover });
    Assert(QuitQuestion.ApplyFix(gs, "open_on_click") && gs.OpenOn == PanelOpenTrigger.Click);
    var off = new GeneralSettings { MakeRoomForTabs = false };
    Assert(QuitQuestion.ApplyFix(off, "make_room_for_tabs") && off is { MakeRoomForTabs: true, ThinLine: false });
    var both = new GeneralSettings { MakeRoomForTabs = false };
    Assert(QuitQuestion.ApplyFix(both, "make_room_for_tabs+open_on_click") && both is { MakeRoomForTabs: true, ThinLine: false, OpenOn: PanelOpenTrigger.Click });
    Assert(QuitQuestion.FixValue([]) == "none" && QuitQuestion.FixValue(["open_on_click", "thin_line"]) == "thin_line+open_on_click");  // display order
    Assert(QuitQuestion.Excludes("thin_line", "make_room_for_tabs") && QuitQuestion.Excludes("make_room_for_tabs", "thin_line") && !QuitQuestion.Excludes("thin_line", "open_on_click"));
    // Every value the cards can produce is in the fixed list, and nothing else is.
    string[] ids = ["thin_line", "make_room_for_tabs", "open_on_click"];
    var values = Enumerable.Range(0, 8).Select(n => ids.Where((_, i) => (n >> i & 1) == 1).ToList())
        .Where(on => !on.Any(a => on.Any(b => QuitQuestion.Excludes(a, b)))).Select(on => QuitQuestion.FixValue(on));
    Assert(values.ToHashSet().SetEquals(QuitQuestion.FixIds) && QuitQuestion.FixIds.Count == 6);
    Assert(!QuitQuestion.ApplyFix(new(), "thin_line+make_room_for_tabs") && !QuitQuestion.ApplyFix(new(), "thin_line+other"));
    Assert(!QuitQuestion.ApplyFix(gs, QuitQuestion.NoFix) && !QuitQuestion.ApplyFix(gs, null) && !QuitQuestion.ApplyFix(gs, "other"));
    return Task.CompletedTask;
});

// ---------- notch position (spec/notch-position.md) ----------

await Test("notch position: new installs get one spot, installs with app spots keep them, a saved choice wins", () =>
{
    Assert(new GeneralSettings().NotchPosition is null);
    Assert(NotchPlacement.Resolve(null, 0) == NotchPositionMode.Everywhere);
    Assert(NotchPlacement.Resolve(null, 2) == NotchPositionMode.PerApp);
    Assert(NotchPlacement.Resolve(NotchPositionMode.Everywhere, 2) == NotchPositionMode.Everywhere);
    Assert(NotchPlacement.Resolve(NotchPositionMode.PerApp, 0) == NotchPositionMode.PerApp);
    return Task.CompletedTask;
});
await Test("notch position: one spot ignores the app in front; per app uses its spot or the center", () =>
{
    var spots = new Dictionary<string, double> { ["chrome.exe"] = -10000, ["code.exe"] = 140 };
    Assert(NotchPlacement.Spot(NotchPositionMode.Everywhere, 80, spots, "chrome.exe") == 80);
    Assert(NotchPlacement.Spot(NotchPositionMode.Everywhere, 80, spots, "notepad.exe") == 80);
    Assert(NotchPlacement.Spot(NotchPositionMode.PerApp, 80, spots, "chrome.exe") == -10000);
    Assert(NotchPlacement.Spot(NotchPositionMode.PerApp, 80, spots, "notepad.exe") == 0);
    return Task.CompletedTask;
});
await Test("notch position: the per-app hint peeks once, on a real move, only where a peek can show", () =>
{
    Assert(NotchPlacement.ShouldHint(NotchPositionMode.PerApp, shown: false, from: 0, to: 140, collapsed: true, gameMode: false));
    Assert(!NotchPlacement.ShouldHint(NotchPositionMode.Everywhere, false, 0, 140, true, false)); // one spot never moves by itself
    Assert(!NotchPlacement.ShouldHint(NotchPositionMode.PerApp, shown: true, 0, 140, true, false));
    Assert(!NotchPlacement.ShouldHint(NotchPositionMode.PerApp, false, 140, 140, true, false));   // the same spot is not a move
    Assert(!NotchPlacement.ShouldHint(NotchPositionMode.PerApp, false, 0, 140, collapsed: false, false));
    Assert(!NotchPlacement.ShouldHint(NotchPositionMode.PerApp, false, 0, 140, true, gameMode: true));
    Assert(NotchPlacement.HintText.Length <= 45 && !NotchPlacement.HintText.Contains('—'));
    return Task.CompletedTask;
});
await Test("notch position: settings round-trip; setup codes leave the spots and the choice out", () =>
{
    var gs = new GeneralSettings { NotchPosition = NotchPositionMode.PerApp, NotchX = -10000, NotchSpotHintShown = true };
    var back = System.Text.Json.JsonSerializer.Deserialize<GeneralSettings>(System.Text.Json.JsonSerializer.Serialize(gs, SettingsStore.Json), SettingsStore.Json)!;
    Assert(back.NotchPosition == NotchPositionMode.PerApp && back.NotchX == -10000 && back.NotchSpotHintShown);
    Assert(System.Text.Json.JsonSerializer.Serialize(gs, SettingsStore.Json).Contains("\"PerApp\""));
    var general = SetupCode.ShellSections.Single(s => s.Id == "general");
    var shared = string.Join(" ", general.Shared.Fields);
    Assert(!shared.Contains("Notch"), shared);
    return Task.CompletedTask;
});

// ---------- making room for tabs (spec/notch-position.md) ----------

// A 1000 DIP display sampled every 8 DIPs from -496: '.' is an empty point (title bar), 'T' a taken one (tab, button).
static bool[] Line(string s) => s.Select(c => c == '.').ToArray();
static string Strip(int tabs, int empty, int buttons) => new string('T', tabs) + new string('.', empty) + new string('T', buttons);

await Test("make room: one answer never moves the pill; a second that agrees 150 ms later does", () =>
{
    var aside = new RoomChoice(false, 300);
    var tucked = new RoomChoice(true, 0);
    // Firefox redrawing for a focus change answers "all taken" once: the pill asks again and does not tuck.
    Assert(NotchPlacement.Confirm(tucked, aside, null, 0, 1000) == RoomStep.Ask);
    // The next answer is the usual one: the pill stays where it was.
    Assert(NotchPlacement.Confirm(aside, aside, tucked, 1000, 1150) == RoomStep.Apply);
    // A second agreeing answer too soon (another trigger inside the same redraw) keeps waiting for the confirmation.
    Assert(NotchPlacement.Confirm(tucked, aside, tucked, 1000, 1005) == RoomStep.Wait);
    // Tabs really fill the strip: the same answer 150 ms later tucks.
    Assert(NotchPlacement.Confirm(tucked, aside, tucked, 1000, 1150) == RoomStep.Apply);
    // A different new answer starts over.
    Assert(NotchPlacement.Confirm(new RoomChoice(false, -200), aside, tucked, 1000, 1150) == RoomStep.Ask);
    // Nothing placed on this display yet (a new display): the first answer applies at once.
    Assert(NotchPlacement.Confirm(tucked, null, null, 0, 0) == RoomStep.Apply);
    return Task.CompletedTask;
});
await Test("make room: title bar, borders and outside are empty; tabs, buttons, menus and content are taken", () =>
{
    foreach (var hit in new long[] { 0, 2, -1, 10, 12, 13, 14, 18 }) Assert(NotchPlacement.IsEmpty(hit), hit.ToString());
    foreach (var hit in new long[] { 1, 3, 5, 8, 9, 20, 21, -2 }) Assert(!NotchPlacement.IsEmpty(hit), hit.ToString());
    return Task.CompletedTask;
});
await Test("make room: an empty own spot stays, untucked, and keeps its edge value", () =>
{
    // Tabs up to -296, empty to 440, buttons after: a 200 DIP pill at the center fits.
    var line = Line(Strip(25, 93, 7));
    Assert(NotchPlacement.Room(line, -496, 8, 0, 200, 400) == new RoomChoice(false, 0));
    Assert(NotchPlacement.Room(Line(new string('.', 125)), -496, 8, 10000, 200, 400) == new RoomChoice(false, 10000));
    return Task.CompletedTask;
});
await Test("make room: tabs under the pill move it to the nearest point of the nearest wide enough stretch", () =>
{
    // Tabs from the left edge to 8 (sample 63), then empty up to the buttons: the pill's left edge lands 8 DIPs past the last tab.
    var line = Line(Strip(64, 54, 7));
    var c = NotchPlacement.Room(line, -496, 8, 0, 200, 400);
    Assert(!c.Tuck && Math.Abs(c.X - (-496 + 64 * 8 + 8 + 100)) < 0.01, c.ToString());
    // Two stretches: the one nearer the own spot wins, even if the other is wider.
    var two = Line(new string('.', 40) + new string('T', 30) + new string('.', 40) + new string('T', 15));
    var left = NotchPlacement.Room(two, -496, 8, -150, 200, 400);
    Assert(!left.Tuck && left.X < -150 && left.X > -400, left.ToString());
    var right = NotchPlacement.Room(two, -496, 8, 150, 200, 400);
    Assert(!right.Tuck && right.X > 0 && right.X <= 400, right.ToString());
    return Task.CompletedTask;
});
await Test("make room: no stretch wide enough tucks at the own spot", () =>
{
    // A full tab strip with a 24 DIP gap before the window buttons (Firefox with many tabs).
    var full = Line(Strip(115, 3, 7));
    Assert(NotchPlacement.Room(full, -496, 8, 120, 200, 400) == new RoomChoice(true, 120));
    Assert(NotchPlacement.Room(Line(new string('T', 125)), -496, 8, 0, 200, 400).Tuck);
    // The room on each side counts: a stretch exactly as wide as the pill is not enough.
    Assert(NotchPlacement.Room(Line(Strip(50, 26, 49)), -496, 8, 0, 200, 400).Tuck);
    return Task.CompletedTask;
});
await Test("make room: a stretch at the display's edge needs no room on that side", () =>
{
    var line = Line(new string('.', 30) + new string('T', 95));
    // From the center, the nearest point leaves 8 DIPs before the first tab.
    var c = NotchPlacement.Room(line, -496, 8, 0, 200, 400);
    Assert(!c.Tuck && c.X == -372, c.ToString());
    // A pill flush with that edge stays flush: no room needed between it and the display's edge.
    Assert(NotchPlacement.Room(line, -496, 8, -10000, 200, 400) == new RoomChoice(false, -10000));
    return Task.CompletedTask;
});
await Test("make room, generated title bars: own spot if empty, else the nearest room, else tucked", () => { PlacementChecks.Room(); return Task.CompletedTask; });
await Test("make room, generated answers: only a new answer that holds for 150 ms moves the pill", () => { PlacementChecks.Confirm(); return Task.CompletedTask; });
await Test("notch position: a released pill lands as in the shared cases", () => { PlacementChecks.Landing(); return Task.CompletedTask; });
await Test("make room: on by default, round-trips, and setup codes carry it", () =>
{
    Assert(new GeneralSettings().MakeRoomForTabs);
    var back = System.Text.Json.JsonSerializer.Deserialize<GeneralSettings>(System.Text.Json.JsonSerializer.Serialize(new GeneralSettings { MakeRoomForTabs = false }, SettingsStore.Json), SettingsStore.Json)!;
    Assert(!back.MakeRoomForTabs);
    Assert(SetupCode.ShellSections.Single(s => s.Id == "general").Shared.Fields.Contains("MakeRoomForTabs"));
    return Task.CompletedTask;
});

await Test("thin line: off by default, round-trips, and setup codes carry it", () =>
{
    Assert(!new GeneralSettings().ThinLine);
    var back = System.Text.Json.JsonSerializer.Deserialize<GeneralSettings>(System.Text.Json.JsonSerializer.Serialize(new GeneralSettings { ThinLine = true }, SettingsStore.Json), SettingsStore.Json)!;
    Assert(back.ThinLine);
    Assert(SetupCode.ShellSections.Single(s => s.Id == "general").Shared.Fields.Contains("ThinLine"));
    return Task.CompletedTask;
});

// ---------- feature choices ----------

await Test("declared feature defaults apply; DisabledModules lists switched-off default-on modules in order", () =>
{
    var gs = new GeneralSettings();
    var c = new TourChoices(TourMode.FirstRun, gs, Ids(), DefaultOff());
    Assert(ModuleList.All.All(m => c.IsOn(m.Id) == m.DefaultEnabled));
    c.SetOn("weather", false);
    c.SetOn("agents", false);
    c.SetOn("clipboard", false);
    c.SetOn("clipboard", true);
    c.Apply(gs, TourEnd.Finished);
    var expected = Ids().Where(id => id is "weather" or "agents").ToList();
    Assert(gs.DisabledModules.SequenceEqual(expected), string.Join(",", gs.DisabledModules));
    return Task.CompletedTask;
});
await Test("untouched features keep their defaults, also when skipped", () =>
{
    var gs = new GeneralSettings();
    new TourChoices(TourMode.FirstRun, gs, Ids(), DefaultOff()).Apply(gs, TourEnd.Skipped);
    Assert(gs.DisabledModules.Count == 0);
    return Task.CompletedTask;
});
await Test("a skip keeps the features toggled so far", () =>
{
    var gs = new GeneralSettings();
    var c = new TourChoices(TourMode.FirstRun, gs, Ids(), DefaultOff());
    c.SetOn("github", false);
    c.Apply(gs, TourEnd.Skipped);
    Assert(gs.DisabledModules.SequenceEqual(["github"]));
    return Task.CompletedTask;
});
await Test("ids the tour does not offer stay in DisabledModules", () =>
{
    var list = TourChoices.DisabledModules(["a", "b", "c"], new HashSet<string>(["c", "a"], StringComparer.OrdinalIgnoreCase), ["future", "B", "notegithub"]);
    Assert(list.SequenceEqual(["future", "notegithub", "a", "c"]), string.Join(",", list));
    return Task.CompletedTask;
});
await Test("every module is in exactly one Features group", () =>
{
    var grouped = ModuleList.TourGroups.SelectMany(g => g.Ids).ToList();
    Assert(grouped.Count == grouped.Distinct().Count());
    Assert(Ids().OrderBy(x => x).SequenceEqual(grouped.OrderBy(x => x)), string.Join(",", Ids().Except(grouped)));
    Assert(ModuleList.All.All(m => m.Glyph.Length > 0));
    return Task.CompletedTask;
});

// ---------- finish and skip ----------

await Test("finish applies the switches as shown", () =>
{
    var gs = new GeneralSettings();
    var c = new TourChoices(TourMode.FirstRun, gs, Ids(), DefaultOff());
    Assert(c.Updates && c.StartWithWindows); // on by default in the tour
    c.SetUpdates(false);
    c.Apply(gs, TourEnd.Finished);
    Assert(!gs.CheckForUpdates && gs.UpdateChecksChoiceMade && gs.StartWithWindows && gs.OnboardingDone);
    return Task.CompletedTask;
});
await Test("skip on a first run: updates on and chosen, start at login unchanged", () =>
{
    var gs = new GeneralSettings();
    new TourChoices(TourMode.FirstRun, gs, Ids(), DefaultOff()).Apply(gs, TourEnd.Skipped);
    Assert(gs.CheckForUpdates && gs.UpdateChecksChoiceMade && !gs.StartWithWindows && gs.OnboardingDone);
    return Task.CompletedTask;
});
await Test("skip keeps toggles the user already changed", () =>
{
    var gs = new GeneralSettings();
    var c = new TourChoices(TourMode.FirstRun, gs, Ids(), DefaultOff());
    c.SetUpdates(false);
    c.SetStartWithWindows(true);
    c.Apply(gs, TourEnd.Skipped);
    Assert(!gs.CheckForUpdates && gs.UpdateChecksChoiceMade && gs.StartWithWindows);
    return Task.CompletedTask;
});
await Test("make room for tabs: the tabs step follows open, starts at the setting, applies on finish or when touched", () =>
{
    var steps = TourChoices.StepIds.ToList();
    Assert(steps.IndexOf("tabs") == steps.IndexOf("open") + 1);
    var gs = new GeneralSettings();
    var c = new TourChoices(TourMode.FirstRun, gs, Ids(), DefaultOff());
    Assert(c.MakeRoomForTabs); // on for a fresh install
    c.SetMakeRoomForTabs(false);
    c.Apply(gs, TourEnd.Finished);
    Assert(!gs.MakeRoomForTabs);
    var skipped = new GeneralSettings { MakeRoomForTabs = false };
    new TourChoices(TourMode.OnDemand, skipped, Ids(), DefaultOff()).Apply(skipped, TourEnd.Skipped);
    Assert(!skipped.MakeRoomForTabs); // untouched: a skip leaves it
    var touched = new GeneralSettings { MakeRoomForTabs = false };
    var t = new TourChoices(TourMode.OnDemand, touched, Ids(), DefaultOff());
    Assert(!t.MakeRoomForTabs);
    t.SetMakeRoomForTabs(true);
    t.Apply(touched, TourEnd.Skipped);
    Assert(touched.MakeRoomForTabs);
    return Task.CompletedTask;
});
await Test("thin line: the tabs step starts at the setting, applies on finish or when touched, and leaves make room as it was", () =>
{
    var gs = new GeneralSettings();
    var c = new TourChoices(TourMode.FirstRun, gs, Ids(), DefaultOff());
    Assert(!c.ThinLine); // off for a fresh install
    c.SetThinLine(true);
    c.Apply(gs, TourEnd.Skipped);
    Assert(gs.ThinLine && gs.MakeRoomForTabs);
    var skipped = new GeneralSettings { ThinLine = true };
    new TourChoices(TourMode.OnDemand, skipped, Ids(), DefaultOff()).Apply(skipped, TourEnd.Skipped);
    Assert(skipped.ThinLine); // untouched: a skip leaves it
    var off = new TourChoices(TourMode.OnDemand, skipped, Ids(), DefaultOff());
    Assert(off.ThinLine);
    off.SetThinLine(false);
    off.Apply(skipped, TourEnd.Finished);
    Assert(!skipped.ThinLine);
    return Task.CompletedTask;
});
await Test("on demand: a skip changes nothing but the flag", () =>
{
    var gs = new GeneralSettings { CheckForUpdates = false, UpdateChecksChoiceMade = true, StartWithWindows = true, OnboardingDone = true };
    new TourChoices(TourMode.OnDemand, gs, Ids(), DefaultOff()).Apply(gs, TourEnd.Skipped);
    Assert(!gs.CheckForUpdates && gs.StartWithWindows && gs.OnboardingDone);
    return Task.CompletedTask;
});
await Test("on demand: the finish switches start at the current values", () =>
{
    var gs = new GeneralSettings { CheckForUpdates = false, UpdateChecksChoiceMade = true, StartWithWindows = false };
    var c = new TourChoices(TourMode.OnDemand, gs, Ids(), DefaultOff());
    Assert(!c.Updates && !c.StartWithWindows);
    c.Apply(gs, TourEnd.Finished);
    Assert(!gs.CheckForUpdates && !gs.StartWithWindows);
    return Task.CompletedTask;
});

// ---------- GitHub device flow ----------

await Test("device code response", () =>
{
    var d = ParseDeviceCode("""{"device_code":"3584d83530557fdd1f46af8289938c8ef79f9dc5","user_code":"WDJB-MJHT","verification_uri":"https://github.com/login/device","expires_in":900,"interval":5}""");
    Assert(d.User == "WDJB-MJHT" && d.VerificationUri == "https://github.com/login/device" && d.ExpiresIn == 900 && d.Interval == 5);
    Throws<GithubException>(() => ParseDeviceCode("""{"error":"device_flow_disabled","error_description":"Device flow is disabled"}"""));
    Throws<GithubException>(() => ParseDeviceCode("""{"device_code":"x","user_code":"A-B","verification_uri":"https://evil.example/login/device"}"""));
    Throws<GithubException>(() => ParseDeviceCode("not json"));
    return Task.CompletedTask;
});
await Test("poll responses: pending, slow_down, expired, denied, success, unknown", () =>
{
    Assert(ParsePoll("""{"error":"authorization_pending","error_description":"..."}""", 5) is { Kind: PollKind.Pending, Interval: 5 });
    Assert(ParsePoll("""{"error":"slow_down","interval":10}""", 5) is { Kind: PollKind.SlowDown, Interval: 10 });
    Assert(ParsePoll("""{"error":"slow_down"}""", 5) is { Kind: PollKind.SlowDown, Interval: 10 });
    Assert(ParsePoll("""{"error":"expired_token"}""", 5) is { Kind: PollKind.Expired, Message: "The code expired." });
    Assert(ParsePoll("""{"error":"access_denied"}""", 5) is { Kind: PollKind.Denied, Message: "Sign-in was cancelled on GitHub." });
    Assert(ParsePoll("""{"access_token":"gho_16C7e42F292c6912E7710c838347Ae178B4a","token_type":"bearer","scope":"read:user"}""", 5) is { Kind: PollKind.Success, Token: "gho_16C7e42F292c6912E7710c838347Ae178B4a" });
    Assert(ParsePoll("""{"error":"incorrect_device_code","error_description":"The device_code provided is not valid."}""", 5) is { Kind: PollKind.Error, Message: "The device_code provided is not valid." });
    Assert(ParsePoll("<html>", 5) is { Kind: PollKind.Error });
    Assert(ParsePoll("[]", 5) is { Kind: PollKind.Error });
    return Task.CompletedTask;
});
await Test("polling waits the interval, slows down when asked, then returns the token", async () =>
{
    var (r, waits) = await Run(Code(interval: 5), ["""{"error":"authorization_pending"}""", """{"error":"slow_down","interval":10}""", """{"error":"authorization_pending"}""", """{"access_token":"gho_abc","token_type":"bearer"}"""]);
    Assert(r is { Kind: PollKind.Success, Token: "gho_abc" });
    Assert(waits.SequenceEqual([5, 5, 10, 10]), string.Join(",", waits));
});
await Test("slow_down without an interval adds 5 seconds", async () =>
{
    var (r, waits) = await Run(Code(interval: 5), ["""{"error":"slow_down"}""", """{"error":"slow_down"}""", """{"access_token":"t"}"""]);
    Assert(r.Kind == PollKind.Success && waits.SequenceEqual([5, 10, 15]), string.Join(",", waits));
});
await Test("expired_token and access_denied end the polling", async () =>
{
    var (expired, w1) = await Run(Code(), ["""{"error":"authorization_pending"}""", """{"error":"expired_token"}"""]);
    Assert(expired.Kind == PollKind.Expired && w1.Count == 2);
    var (denied, w2) = await Run(Code(), ["""{"error":"access_denied"}"""]);
    Assert(denied.Kind == PollKind.Denied && w2.Count == 1);
});
await Test("the code runs out after expires_in without another request", async () =>
{
    var (r, waits) = await Run(Code(interval: 5, expiresIn: 12), ["""{"error":"authorization_pending"}""", """{"error":"authorization_pending"}""", """{"error":"authorization_pending"}"""]);
    Assert(r.Kind == PollKind.Expired && waits.Count == 3, string.Join(",", waits));
});
await Test("a network error stops polling with a message (no tight retry loop)", async () =>
{
    var polls = 0;
    var r = await WaitForTokenAsync(Code(), _ => { polls++; throw new HttpRequestException("offline"); }, (_, _) => Task.CompletedTask, CancellationToken.None);
    Assert(r is { Kind: PollKind.Error, Message: "No connection to GitHub." } && polls == 1);
});
await Test("cancel stops polling", async () =>
{
    using var cts = new CancellationTokenSource();
    var polls = 0;
    try
    {
        await WaitForTokenAsync(Code(), _ => { polls++; cts.Cancel(); return Task.FromResult("""{"error":"authorization_pending"}"""); },
            (_, ct) => { ct.ThrowIfCancellationRequested(); return Task.CompletedTask; }, cts.Token);
        Assert(false, "expected cancellation");
    }
    catch (OperationCanceledException) { }
    Assert(polls == 1);
});
await Test("no client id: sign-in stays hidden and the token box is the way in", () =>
{
    Assert(!ShowSignIn("", demo: false));
    Assert(!ShowSignIn("  ", demo: false));
    Assert(ShowSignIn("", demo: true)); // snapshots show the sign-in UI with a made-up code
    Assert(ShowSignIn("Ov23liExample", demo: false));
    Assert(ShowSignIn(ClientId, demo: false)); // the shipped app offers it
    return Task.CompletedTask;
});

Console.WriteLine($"{checks - failures}/{checks} onboarding checks passed.");
return failures == 0 ? 0 : 1;

static List<string> Ids() => ModuleList.All.Select(m => m.Id).ToList();
static IEnumerable<string> DefaultOff() => ModuleList.All.Where(m => !m.DefaultEnabled).Select(m => m.Id);

static DeviceCode Code(int interval = 5, int expiresIn = 900) => new("dev", "WDJB-MJHT", "https://github.com/login/device", expiresIn, interval);

/// <summary>Runs the polling loop over canned responses; returns the result and every wait in seconds.</summary>
static async Task<(Poll Result, List<int> Waits)> Run(DeviceCode code, string[] responses)
{
    var waits = new List<int>();
    var i = 0;
    var r = await WaitForTokenAsync(code, _ => Task.FromResult(responses[Math.Min(i++, responses.Length - 1)]),
        (t, _) => { waits.Add((int)t.TotalSeconds); return Task.CompletedTask; }, CancellationToken.None);
    return (r, waits);
}

async Task Test(string name, Func<Task> test)
{
    checks++;
    try { await test(); Console.WriteLine("PASS " + name); }
    catch (Exception ex) { failures++; Console.WriteLine("FAIL " + name + ": " + ex); }
}

static void Assert(bool condition, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string? what = null)
{
    if (!condition) throw new Exception("Assertion failed: " + what);
}

static void Throws<T>(Action a) where T : Exception
{
    try { a(); }
    catch (T) { return; }
    throw new Exception($"Expected {typeof(T).Name}");
}
