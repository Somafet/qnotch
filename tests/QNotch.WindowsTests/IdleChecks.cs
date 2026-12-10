using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using QNotch.Interop;
using QNotch.Modules.Agents;
using QNotch.Modules.Stats;
using QNotch.Shell;
using QNotch.Theme;

/// <summary>What keeps idle CPU low must not change what the app sees.</summary>
internal static class IdleChecks
{
    /// <summary>The network rates of a collapsed sample come from the same interfaces as those of an open panel.</summary>
    public static void Network()
    {
        var sampler = new SystemSampler();
        Thread.Sleep(100);
        var open = sampler.Sample(null, fast: true);
        Thread.Sleep(100);
        var collapsed = sampler.Sample(null, fast: false);
        Require(open.NetDown is not null == collapsed.NetDown is not null, "the collapsed sample lost the network rates");
        Require(collapsed.NetDown is null or < 10e9, $"the collapsed sample read other interfaces: {collapsed.NetDown} bytes a second");
    }

    /// <summary>The window's own moves are reported at once. Other events of the process pause the hook; a move during the pause is reported after it.</summary>
    public static void LocationHook()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var watched = Window("watched");
                using var other = Window("other");
                using var shellHook = new ShellHookWatcher();
                using var watcher = new TitleBarWatcher(shellHook);
                var seen = 0;
                watcher.Changed += () => seen++;
                watcher.Watch(watched.Handle);
                Move(watched, 30);
                Pump(100);
                Require(seen > 0, "a move was not reported");

                seen = 0;
                Move(other, 30);
                Pump(50); // the hook is paused now
                Move(watched, 60);
                Pump(50);
                Require(seen == 0, "another window's event did not pause the hook");
                Pump(TitleBarWatcher.PauseMs + 100);
                Require(seen == 1, $"a move during the pause was reported {seen} times");

                seen = 0;
                Move(watched, 90);
                Pump(100);
                Require(seen > 0, "the hook did not come back");

                seen = 0;
                Move(other, 60);
                Pump(TitleBarWatcher.PauseMs + 150);
                Require(seen == 0, "an event of another window was reported");

                Move(other, 90);
                Pump(50);
                watcher.Watch(0); // stopping during a pause
                Move(watched, 120);
                Pump(TitleBarWatcher.PauseMs + 100);
                Require(seen == 0, "a stopped watcher reported a move");
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new InvalidOperationException("Location hook", failure);
    }

    /// <summary>A cached line follows the inherited text color. A theme switch changes the Foreground, which asks for a render but no measure.</summary>
    public static void TextColor()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var (dark, light) = (new SolidColorBrush(Colors.Black), new SolidColorBrush(Colors.White));
                dark.Freeze();
                light.Freeze();
                foreach (var numerals in new[] { FontNumeralAlignment.Tabular, FontNumeralAlignment.Normal }) // the TextFormatter line and the TextBlock one
                {
                    var text = new CachedText { Text = "12:34" };
                    var host = new Decorator { Child = text, UseLayoutRounding = true };
                    Typography.SetNumeralAlignment(host, numerals);
                    TextElement.SetForeground(host, dark);
                    host.Measure(new Size(200, 50));
                    host.Arrange(new Rect(0, 0, 200, 50));
                    Require(Drawn(text).SequenceEqual([dark]), $"{numerals}: the line was not drawn in the inherited color");
                    TextElement.SetForeground(host, light);
                    host.UpdateLayout();
                    Require(Drawn(text).SequenceEqual([light]), $"{numerals}: the line kept its color after the inherited one changed");
                }
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new InvalidOperationException("Cached text color", failure);
    }

    /// <summary>The brushes an element's text is drawn with.</summary>
    static Brush[] Drawn(Visual v)
    {
        var brushes = new List<Brush>();
        void Walk(Drawing? d)
        {
            if (d is DrawingGroup g) foreach (var child in g.Children) Walk(child);
            else if (d is GlyphRunDrawing { ForegroundBrush: { } b }) brushes.Add(b);
        }
        Walk(VisualTreeHelper.GetDrawing(v));
        return brushes.Distinct().ToArray();
    }

    static HwndSource Window(string name) => new(new HwndSourceParameters(name, 80, 60)
    { PositionX = -20000, PositionY = 0, WindowStyle = unchecked((int)0x90000000), ExtendedWindowStyle = 0x08000080 }); // popup, visible; no activation, tool window

    static void Move(HwndSource w, int x) => Native.SetWindowPos(w.Handle, 0, -20000 + x, 0, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);

    static void Pump(int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    /// <summary>T3 Code's database: threads with a live run, those seen before, and those a hook reported. Not the finished rest.</summary>
    public static void T3()
    {
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "qnotch-t3-" + Guid.NewGuid())).FullName;
        try
        {
            var path = Path.Combine(dir, "statev2.sqlite");
            Exec(path, """
                CREATE TABLE orchestration_v2_projection_threads (thread_id TEXT PRIMARY KEY, project_id TEXT, title TEXT, payload_json TEXT, deleted_at TEXT, archived_at TEXT);
                CREATE TABLE orchestration_v2_projection_runs (run_id TEXT PRIMARY KEY, thread_id TEXT, ordinal INTEGER, provider TEXT, provider_thread_id TEXT, status TEXT, requested_at TEXT, completed_at TEXT, payload_json TEXT);
                CREATE TABLE orchestration_v2_projection_provider_threads (provider_thread_id TEXT PRIMARY KEY, thread_id TEXT, payload_json TEXT);
                CREATE TABLE orchestration_v2_projection_runtime_requests (thread_id TEXT, node_id TEXT, kind TEXT, status TEXT, created_at TEXT);
                CREATE TABLE orchestration_v2_projection_nodes (node_id TEXT PRIMARY KEY, run_id TEXT);
                CREATE TABLE projection_projects (project_id TEXT PRIMARY KEY, workspace_root TEXT);
                INSERT INTO projection_projects VALUES ('p', 'C:\code');
                """);
            // thread, native session, runs by ordinal, archived
            AddThread(path, "running", "n-running", "completed,running");
            AddThread(path, "waiting", "n-waiting", "waiting");
            AddThread(path, "done", "n-done", "completed");
            AddThread(path, "queued", "n-queued", "completed,queued");
            AddThread(path, "archived", "n-archived", "running", archived: true);
            Exec(path, "INSERT INTO orchestration_v2_projection_runtime_requests VALUES ('waiting', 'node', 'user_input', 'pending', '2026'); INSERT INTO orchestration_v2_projection_nodes VALUES ('node', 'waiting-0');");

            string[] Read(string[] threads, string[] sessions) => T3Sessions.Read(path, threads, sessions).Select(s => $"{s.Thread}:{s.Status}:{s.Run}").Order(StringComparer.Ordinal).ToArray();
            string[] live = ["queued:Done:queued-0", "running:Working:running-1", "waiting:NeedsYou:waiting-0"];
            Equal(Read([], []), live);
            Equal(Read(["done", "archived", "no such thread"], []), ["done:Done:done-0", .. live]);
            Equal(Read([], ["n-done", "n-archived", "no such \" session"]), ["done:Done:done-0", .. live]);
            Equal(Read(["done", "running"], ["n-done", "n-running"]), ["done:Done:done-0", .. live]);
            var one = T3Sessions.Read(path, [], []).Single(s => s.Thread == "running");
            Require(one is { Session: "n-running", Agent: "codex", Title: "Title of running", Cwd: @"C:\code" }, $"unexpected row {one}");
        }
        finally { Directory.Delete(dir, true); }
    }

    static void AddThread(string path, string id, string native, string runs, bool archived = false)
    {
        Exec(path, $"INSERT INTO orchestration_v2_projection_threads VALUES ('{id}', 'p', 'Title of {id}', '{{}}', NULL, {(archived ? "'2026'" : "NULL")});");
        Exec(path, $"INSERT INTO orchestration_v2_projection_provider_threads VALUES ('p-{id}', '{id}', '{{\"nativeThreadRef\":{{\"nativeId\":\"{native}\",\"driver\":\"codex\"}}}}');");
        foreach (var (status, i) in runs.Split(',').Select((s, i) => (s, i)))
            Exec(path, $"INSERT INTO orchestration_v2_projection_runs VALUES ('{id}-{i}', '{id}', {i}, 'codex', 'p-{id}', '{status}', '2026-01-01T00:00:00Z', NULL, '{{}}');");
    }

    static void Exec(string path, string sql)
    {
        Require(sqlite3_open(path, out var db) == 0, "the test database cannot be created");
        var rc = sqlite3_exec(db, sql, 0, 0, 0);
        sqlite3_close(db);
        Require(rc == 0, $"SQL failed with {rc}: {sql}");
    }

    [DllImport("winsqlite3.dll")] static extern int sqlite3_open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out nint db);
    [DllImport("winsqlite3.dll")] static extern int sqlite3_exec(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, nint callback, nint arg, nint error);
    [DllImport("winsqlite3.dll")] static extern int sqlite3_close(nint db);

    static void Equal(string[] got, string[] want) =>
        Require(got.SequenceEqual(want.Order(StringComparer.Ordinal)), $"got {string.Join(", ", got)}; expected {string.Join(", ", want)}");

    static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
}
