using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using QNotch.Core;
using QNotch.Modules;

internal static class AnalyticsChecks
{
    static void Check(bool value) { if (!value) throw new Exception("Analytics contract failed"); }
    internal sealed class Transport : HttpMessageHandler
    {
        internal readonly List<string> Bodies = [];
        internal HttpStatusCode Status = HttpStatusCode.OK;
        internal bool Block;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Check(request.RequestUri!.AbsolutePath == "/batch/");
            Bodies.Add(await request.Content!.ReadAsStringAsync(token));
            if (Block) await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage(Status);
        }
    }
    internal static void Run() => RunAsync().GetAwaiter().GetResult();
    internal static void Measure()
    {
        var transport = new Transport();
        using var analytics = new Analytics("phc_synthetic", new Uri("https://example.invalid/batch/"), () => true,
            () => (Analytics.Hash("synthetic-account"), Analytics.Hash("synthetic-install"), "codex"), new HttpClient(transport));
        analytics.Record("media", "play_pause");
        analytics.FlushAsync().GetAwaiter().GetResult();
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        Thread.Sleep(15000);
        process.Refresh();
        var cpu = process.TotalProcessorTime; var start = process.WorkingSet64;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Thread.Sleep(30000);
        process.Refresh();
        Console.WriteLine(JsonSerializer.Serialize(new { workload = "configured analytics service only; synthetic identity and mocked HTTP; no WPF app/providers", warmup_seconds = 15, interval_seconds = clock.Elapsed.TotalSeconds,
            cpu_percent_one_core_ticks = (process.TotalProcessorTime - cpu).TotalSeconds / clock.Elapsed.TotalSeconds * 100,
            resident_bytes_start = start, resident_bytes_end = process.WorkingSet64, sends = transport.Bodies.Count, buffered = analytics.Buffered }));
    }
    static async Task RunAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var enabled = false; var reads = 0;
        var transport = new Transport();
        using var analytics = new Analytics("phc_test", new Uri("https://example.invalid/batch/"), () => enabled,
            () => { reads++; return (Analytics.Hash("synthetic-account"), Analytics.Hash("synthetic-install"), "codex"); },
            new HttpClient(transport), false, () => now);
        Check(new GeneralSettings().ShareUsageData);
        analytics.Record("media", "play_pause");
        await analytics.FlushAsync();
        Check(reads == 0 && transport.Bodies.Count == 0);
        enabled = true;
        analytics.Record("clipboard", "personal clipboard content");
        analytics.Record("settings", "change", target: "personal setting text");
        Check(reads == 0 && analytics.Buffered == 0);
        analytics.Record("media", "play_pause");
        transport.Status = HttpStatusCode.ServiceUnavailable;
        await analytics.FlushAsync();
        Check(reads == 1 && analytics.Buffered == 1);
        var first = transport.Bodies.Single();
        now = now.AddMinutes(6);
        transport.Status = HttpStatusCode.OK;
        await analytics.FlushAsync();
        Check(first == transport.Bodies[1]); // UUID, timestamp and identity remain identical across retries.
        using (var payload = JsonDocument.Parse(first))
        {
            var ev = payload.RootElement.GetProperty("batch")[0];
            var props = ev.GetProperty("properties");
            Check(ev.GetProperty("event").GetString() == "qnotch_action");
            Check(!props.GetProperty("$process_person_profile").GetBoolean());
            Check(props.EnumerateObject().Select(p => p.Name).Order().SequenceEqual(new[] {
                "$process_person_profile", "action", "app_version", "identity_source", "install_id", "module", "outcome", "platform", "schema_version", "surface" }.Order()));
            Check(!first.Contains("synthetic-account") && !first.Contains("synthetic-install"));
        }
        for (var i = 0; i < 1100; i++) analytics.Record("media", "next");
        Check(analytics.Buffered == 1000);
        await analytics.FlushAsync();
        Check(analytics.Buffered == 0);
        Check(transport.Bodies.Skip(2).All(b => JsonDocument.Parse(b).RootElement.GetProperty("batch").GetArrayLength() <= 20));
        analytics.Record("media", "next");
        enabled = false;
        var sent = transport.Bodies.Count;
        await analytics.FlushAsync();
        Check(analytics.Buffered == 0 && transport.Bodies.Count == sent);
        enabled = true;
        analytics.Record("media", "next");
        transport.Status = HttpStatusCode.ServiceUnavailable;
        await analytics.FlushAsync();
        now = now.AddMinutes(31);
        analytics.Record("media", "previous");
        transport.Status = HttpStatusCode.OK;
        await analytics.FlushAsync();
        Check(analytics.Buffered == 0);
        Check(!transport.Bodies.Last().Contains("\"action\":\"next\""));
        analytics.Record("media", "next");
        transport.Status = HttpStatusCode.Unauthorized;
        await analytics.FlushAsync();
        Check(analytics.Buffered == 0); // Permanent batch rejection is never retried.
        now = now.AddMinutes(6);
        analytics.Record("settings", "change_feature", target: "media", enabled: false);
        transport.Status = HttpStatusCode.OK;
        await analytics.FlushAsync();
        using (var target = JsonDocument.Parse(transport.Bodies.Last()))
        {
            var props = target.RootElement.GetProperty("batch")[0].GetProperty("properties");
            Check(props.GetProperty("target").GetString() == "media" && !props.GetProperty("enabled").GetBoolean());
        }
        analytics.Record("media", "next");
        transport.Block = true;
        var sending = analytics.FlushAsync();
        enabled = false;
        analytics.Clear();
        await sending;
        enabled = true;
        transport.Block = false;
        Check(analytics.Buffered == 0); // Consent generation cannot resurrect an in-flight batch.

        var root = Path.Combine(Path.GetTempPath(), "qnotch-analytics-" + Guid.NewGuid());
        Directory.CreateDirectory(Path.Combine(root, "home", ".codex"));
        try
        {
            var home = Path.Combine(root, "home"); var data = Path.Combine(root, "data");
            var anonymous = Analytics.ReadIdentity(data, home);
            Check(anonymous == Analytics.ReadIdentity(data, home));
            File.WriteAllText(Path.Combine(home, ".claude.json"), "{\"userID\":\"synthetic-claude\"}");
            var claude = Analytics.ReadIdentity(data, home);
            Check(claude.Distinct == Analytics.Hash("synthetic-claude") && claude.Install == anonymous.Install);
            File.WriteAllText(Path.Combine(home, ".codex", "auth.json"), "{\"tokens\":{\"account_id\":\"synthetic-codex\"}}");
            Check(Analytics.ReadIdentity(data, home).Distinct == Analytics.Hash("synthetic-codex"));
            File.WriteAllText(Path.Combine(home, ".codex", "auth.json"), "{bad json");
            Check(Analytics.ReadIdentity(data, home) == claude);
        }
        finally { Directory.Delete(root, true); }
        var env = Environment.GetEnvironmentVariable("QNOTCH_TELEMETRY_ENABLED");
        try { Environment.SetEnvironmentVariable("QNOTCH_TELEMETRY_ENABLED", "false"); Check(!Analytics.EnvironmentAllows); }
        finally { Environment.SetEnvironmentVariable("QNOTCH_TELEMETRY_ENABLED", env); }
        Analytics.Start(new GeneralSettings(), true);
        Check(Analytics.Current is null); // Diagnostics never initialize transport or identity.

        var fixtures = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../fixtures/analytics"));
        using var catalog = JsonDocument.Parse(File.ReadAllText(Path.Combine(fixtures, "catalog-v1.json")));
        foreach (var module in catalog.RootElement.GetProperty("modules").EnumerateObject())
            foreach (var action in module.Value.EnumerateArray()) Check(AnalyticsCatalog.Allows(module.Name, action.GetString()!));
        using var vectors = JsonDocument.Parse(File.ReadAllText(Path.Combine(fixtures, "identity-v1.json")));
        foreach (var vector in vectors.RootElement.GetProperty("vectors").EnumerateArray())
            Check(Analytics.Hash(vector.GetProperty("raw").GetString()!) == vector.GetProperty("sha256").GetString());
        var targets = catalog.RootElement.GetProperty("targets").EnumerateArray().Select(t => t.GetString()!).ToHashSet();
        Check(targets.SetEquals(AnalyticsCatalog.Targets));
        // Every module can be named: qnotch_active's modules, tab and feature events drop an id the catalog lacks.
        foreach (var m in ModuleList.All) Check(AnalyticsCatalog.Targets.Contains(Analytics.Canonical(m.Id)!));
        await QuitReasonAsync(targets, catalog.RootElement.GetProperty("quit_fixes").EnumerateArray().Select(f => f.GetString()!));
        var lifecycle = catalog.RootElement.GetProperty("lifecycle");
        Check(lifecycle.GetProperty("event").GetString() == "qnotch_active");
        Check(new[] { "launch", "day" }.SequenceEqual(lifecycle.GetProperty("reasons").EnumerateArray().Select(r => r.GetString())));
        Check(new[] { "clean", "unclean", "none" }.SequenceEqual(lifecycle.GetProperty("previous_exit").EnumerateArray().Select(r => r.GetString())));
        Check(AnalyticsCatalog.Styles.SequenceEqual(lifecycle.GetProperty("styles").EnumerateArray().Select(s => s.GetString())));
        // Every saved style has a fixed value, and a collection never says which of its themes shows.
        foreach (var id in SurfaceStyles.Ids) Check(AnalyticsCatalog.Style(id) == (id.StartsWith(SurfaceStyles.PackPrefix) ? "collection" : id));
        Check(AnalyticsCatalog.Style("My own theme") is null && AnalyticsCatalog.Style("pack-9") is null);

        // Channels: fixed values only, and every Windows value is reachable.
        var channels = new[] {
            Analytics.Channel(true, true, true, @"C:\Program Files\WindowsApps\Somafet.QNotch_0.9.2.0_x64__x\QNotch.exe"),
            Analytics.Channel(false, true, true, @"C:\Users\x\AppData\Local\Microsoft\WinGet\Packages\Somafet.QNotch_Microsoft.Winget.Source_8wekyb3d8bbwe\QNotch.exe"),
            Analytics.Channel(false, true, true, @"C:\Users\x\scoop\apps\qnotch\current\QNotch.exe"),
            Analytics.Channel(false, true, true, @"C:\ProgramData\chocolatey\lib\qnotch\tools\QNotch.exe"),
            Analytics.Channel(false, true, true, @"D:\Tools\QNotch\QNotch.exe"),
            Analytics.Channel(false, true, false, @"C:\Users\x\Downloads\QNotch.exe"),
            Analytics.Channel(false, false, true, @"C:\ProgramData\chocolatey\lib\qnotch\tools\QNotch.exe") };
        Check(channels.SequenceEqual(lifecycle.GetProperty("channels").GetProperty("windows").EnumerateArray().Select(c => c.GetString())));
        Check(Analytics.Channel(false, true, false, null) == "exe");

        // Continuous controls: one action per gesture, a new one after a pause of at least Gestures.Gap.
        Check(Analytics.Gestures.Starts("test/slider", 10_000) && !Analytics.Gestures.Starts("test/slider", 11_000)
            && !Analytics.Gestures.Starts("test/slider", 12_400) && Analytics.Gestures.Starts("test/slider", 13_900)
            && Analytics.Gestures.Starts("test/other", 13_900));

        // Agent hooks: one cli_hook per session.
        var agents = new QNotch.Modules.Agents.AgentsModule();
        Check(agents.FirstHook("session-a") && !agents.FirstHook("session-a") && agents.FirstHook("session-b"));

        await LifecycleAsync();
    }

    /// <summary>The welcome tour's Weather row (spec/analytics.md): its search and place choice are the tour's, not use of the module.
    /// A running Weather module records the choice itself, so the tour adds nothing then.</summary>
    internal static void TourWeather()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var transport = new Transport();
            var analytics = new Analytics("phc_test", new Uri("https://example.invalid/batch/"), () => true,
                () => (Analytics.Hash("synthetic-account"), Analytics.Hash("synthetic-install"), "anonymous"), new HttpClient(transport), false);
            var previous = Analytics.Current;
            Analytics.Current = analytics;
            try
            {
                var store = new SettingsStore { ReadOnly = true }; // nothing written, no request
                var set = new QNotch.Modules.Weather.WeatherSettings();
                store.Save("weather", set);                         // the row reads this, not the machine's weather.json
                var row = QNotch.Modules.Weather.WeatherSetup.Create(new SetupContext { Settings = store, Shortcuts = null! });
                var search = ((System.Windows.Controls.Panel)row.Action).Children.OfType<System.Windows.Controls.Button>().Single();
                search.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); // an empty box still counts as a search
                var place = new QNotch.Modules.Weather.WeatherPlace { Name = "Berlin", Detail = "Germany" };
                QNotch.Modules.Weather.WeatherSetup.Choose(store, set, place);
                Check(analytics.Buffered == 2 && set.Place == place);
                Action<QNotch.Modules.Weather.WeatherPlace> running = _ => { };
                QNotch.Modules.Weather.WeatherSetup.PlaceChosen += running;
                try { QNotch.Modules.Weather.WeatherSetup.Choose(store, set, place); }
                finally { QNotch.Modules.Weather.WeatherSetup.PlaceChosen -= running; }
                Check(analytics.Buffered == 2);
                analytics.Dispose();
                var sent = transport.Bodies.SelectMany(b => JsonDocument.Parse(b).RootElement.GetProperty("batch").EnumerateArray()).Select(e => e.GetProperty("properties")).ToArray();
                Check(sent.Select(p => p.GetProperty("module").GetString() + "/" + p.GetProperty("action").GetString()).SequenceEqual(new[] { "weather/search", "weather/select_place" }));
                Check(sent.All(p => p.GetProperty("surface").GetString() == "onboarding"));
            }
            catch (Exception ex) { failure = ex; }
            finally { Analytics.Current = previous; analytics.Dispose(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new InvalidOperationException("Tour weather analytics failed", failure);
    }

    /// <summary>One event per answer, with only the allowed note and fix fields, including on the exit flush.</summary>
    static async Task QuitReasonAsync(HashSet<string> catalogTargets, IEnumerable<string> fixes)
    {
        Check(AnalyticsCatalog.Allows("shell", "quit") && AnalyticsCatalog.Allows("shell", "quit_reason"));
        Check(QuitQuestion.Targets.Count() == 7 && QuitQuestion.Targets.All(t => AnalyticsCatalog.Targets.Contains(t) && catalogTargets.Contains(t)));
        var transport = new Transport();
        var analytics = new Analytics("phc_test", new Uri("https://example.invalid/batch/"), () => true,
            () => (Analytics.Hash("synthetic-account"), Analytics.Hash("synthetic-install"), "anonymous"), new HttpClient(transport), false);
        analytics.Record("shell", "quit", "tray");
        analytics.Record("shell", "quit_reason", "tray", "quit_back_later");
        analytics.Record("shell", "quit_reason", "ui", "quit_skipped");
        analytics.Record("shell", "quit_reason", "ui", "quit_because I said so"); // free text is never accepted as a target
        analytics.RecordQuitReason("tray", "quit_missing_feature", "  calendar\r\nsync ");
        analytics.RecordQuitReason("ui", "quit_missing_feature", null);
        analytics.RecordQuitReason("ui", "quit_not_working", "  play\r\nfailed ", "thin_line");
        analytics.RecordQuitReason("ui", "quit_missing_feature", "   ");
        analytics.RecordQuitReason("tray", "quit_in_the_way", "  accidental\thover ", "thin_line+open_on_click");
        analytics.RecordQuitReason("tray", "quit_in_the_way", "covers tabs", QuitQuestion.NoFix);
        analytics.RecordQuitReason("tray", "quit_in_the_way", null, "some other text");
        analytics.RecordQuitReason("tray", "quit_not_useful", "dropped", "thin_line");
        analytics.RecordQuitReason("tray", "quit_not_working", null);
        analytics.RecordQuitReason("ui", "quit_in_the_way", " \r\n ");
        analytics.RecordQuitReason("ui", "quit_in_the_way", new string('x', 199) + "😀");
        analytics.RecordQuitReason("ui", "quit_skipped", "dropped");
        Check(analytics.Buffered == 15);
        analytics.Dispose(); // exit: the best-effort flush includes an answer recorded a moment before
        var sent = transport.Bodies.SelectMany(b => JsonDocument.Parse(b).RootElement.GetProperty("batch").EnumerateArray()).Select(e => e.GetProperty("properties")).ToArray();
        Check(sent.Length == 15);
        Check(sent[7].GetProperty("fix").GetString() == "thin_line+open_on_click" && sent[8].GetProperty("fix").GetString() == "none" && !sent[8].TryGetProperty("missing_feature", out _));
        Check(sent.Where((_, i) => i is not (7 or 8)).All(p => !p.TryGetProperty("fix", out _))); // fixed values only, and only on this answer
        Check(QuitQuestion.FixIds.SequenceEqual(fixes));
        Check(sent[3].GetProperty("target").GetString() == "quit_missing_feature" && sent[3].GetProperty("missing_feature").GetString() == "calendar sync"
            && sent[3].GetProperty("surface").GetString() == "tray");
        Check(sent[4].GetProperty("target").GetString() == "quit_missing_feature" && !sent[4].TryGetProperty("missing_feature", out _));
        Check(sent[5].GetProperty("target").GetString() == "quit_not_working" && sent[5].GetProperty("quit_feedback").GetString() == "play failed");
        Check(sent[7].GetProperty("quit_feedback").GetString() == "accidental hover" && sent[8].GetProperty("quit_feedback").GetString() == "covers tabs");
        Check(sent[13].GetProperty("quit_feedback").GetString() == new string('x', 199));
        Check(sent.Where((_, i) => i is not (5 or 7 or 8 or 13)).All(p => !p.TryGetProperty("quit_feedback", out _)));
        Check(sent.Where((_, i) => i != 3).All(p => !p.TryGetProperty("missing_feature", out _)));
        Check(!sent[6].TryGetProperty("missing_feature", out _));
        Check(sent.Take(3).All(p => !p.TryGetProperty("missing_feature", out _)));
        Check(!sent[0].TryGetProperty("target", out _) && sent[0].GetProperty("action").GetString() == "quit");
        Check(sent[1].GetProperty("action").GetString() == "quit_reason" && sent[1].GetProperty("surface").GetString() == "tray"
            && sent[1].GetProperty("target").GetString() == "quit_back_later" && sent[1].GetProperty("module").GetString() == "shell");
        Check(sent[2].GetProperty("surface").GetString() == "ui" && sent[2].GetProperty("target").GetString() == "quit_skipped");
    }

    static async Task LifecycleAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "qnotch-analytics-life-" + Guid.NewGuid());
        var state = Path.Combine(root, "analytics-run-state");
        var now = new DateTimeOffset(2026, 11, 16, 23, 59, 0, TimeSpan.Zero);
        var enabled = true;
        var style = "midnight";
        Analytics Create(Transport transport) => new("phc_test", new Uri("https://example.invalid/batch/"), () => enabled,
            () => (Analytics.Hash("synthetic-account"), Analytics.Hash("synthetic-install"), "anonymous"), new HttpClient(transport), false, () => now);
        static JsonElement[] Events(Transport transport) => transport.Bodies.SelectMany(b => JsonDocument.Parse(b).RootElement.GetProperty("batch").EnumerateArray()).ToArray();
        try
        {
            var first = new Transport();
            using (var life = Create(first))
            {
                life.Heartbeat();
                Check(life.Buffered == 0); // no day event before the launch
                life.Launched(["timer", "stats", "note", "not-a-module", "stats"], "zip", state, () => style);
                Check(File.ReadAllText(state) == "running");
                life.Heartbeat();
                Check(life.Buffered == 1); // same UTC day as the launch
                now = now.AddMinutes(2);
                style = "pack-3"; // the day event reads it again
                life.Heartbeat(); life.Heartbeat();
                Check(life.Buffered == 2); // one day event per new UTC day
                await life.FlushAsync();
            }
            Check(File.ReadAllText(state) == "exited");
            var events = Events(first);
            Check(events.Length == 2 && events.All(e => e.GetProperty("event").GetString() == "qnotch_active"));
            var launch = events[0].GetProperty("properties");
            Check(launch.EnumerateObject().Select(p => p.Name).Order().SequenceEqual(new[] {
                "$process_person_profile", "app_version", "channel", "identity_source", "install_id", "modules", "platform", "previous_exit", "reason", "schema_version", "style" }.Order()));
            Check(launch.GetProperty("style").GetString() == "midnight");
            Check(launch.GetProperty("reason").GetString() == "launch" && launch.GetProperty("previous_exit").GetString() == "none" && launch.GetProperty("channel").GetString() == "zip");
            Check(launch.GetProperty("modules").EnumerateArray().Select(m => m.GetString()).SequenceEqual(new[] { "notes", "pomodoro", "stats" }));
            Check(!launch.GetProperty("$process_person_profile").GetBoolean());
            var day = events[1].GetProperty("properties");
            Check(day.GetProperty("reason").GetString() == "day" && !day.TryGetProperty("previous_exit", out _) && day.GetProperty("style").GetString() == "collection");

            string PreviousExit()
            {
                var transport = new Transport();
                using (var life = Create(transport)) { life.Launched(["stats"], "exe", state, () => style); life.FlushAsync().GetAwaiter().GetResult(); }
                return Events(transport).Single().GetProperty("properties").GetProperty("previous_exit").GetString()!;
            }
            Check(PreviousExit() == "clean");
            File.WriteAllText(state, "running"); // the last run never reached its exit
            Check(PreviousExit() == "unclean");

            enabled = false;
            File.Delete(state);
            var off = new Transport();
            using (var life = Create(off)) { life.Launched(["stats"], "exe", state, () => style); life.Heartbeat(); Check(life.Buffered == 0); }
            Check(!File.Exists(state) && off.Bodies.Count == 0); // opted out: no marker, nothing sent
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
