using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using QNotch.Core;

namespace QNotch.Modules.Agents;

internal sealed record T3Session(string Thread, string Session, string Run, string Agent, string Title, string Cwd,
    AgentStatus Status, DateTime Since, string Message, string Link = "");

/// <summary>T3's durable run state, independent of whether its provider executes user hooks.</summary>
internal static class T3Sessions
{
    // T3 keeps every conversation. Only these can matter: a thread with a run that has not ended (T3 indexes exactly this list of statuses),
    // a thread seen running before (?1, a JSON array), and the thread of a session that a hook reported (?2, only added when there is one:
    // it reads every provider thread).
    const string Live = """
        SELECT thread_id FROM orchestration_v2_projection_runs WHERE status IN ('queued', 'preparing', 'starting', 'running', 'waiting')
        UNION SELECT value FROM json_each(?1)
        """;
    const string HookThreads = """
         UNION SELECT thread_id FROM orchestration_v2_projection_provider_threads
        WHERE json_extract(payload_json, '$.nativeThreadRef.nativeId') IN (SELECT value FROM json_each(?2))
        """;
    const string Query = """
        SELECT t.thread_id, coalesce(json_extract(p.payload_json, '$.nativeThreadRef.nativeId'), ''),
               r.run_id, coalesce(json_extract(p.payload_json, '$.nativeThreadRef.driver'), r.provider), t.title,
               coalesce(json_extract(t.payload_json, '$.worktreePath'), project.workspace_root, ''),
               r.status, coalesce(r.completed_at, json_extract(r.payload_json, '$.startedAt'), r.requested_at),
               coalesce((SELECT q.kind FROM orchestration_v2_projection_runtime_requests q
                         JOIN orchestration_v2_projection_nodes n ON n.node_id = q.node_id
                         WHERE q.thread_id = t.thread_id AND n.run_id = r.run_id AND q.status = 'pending'
                         ORDER BY q.created_at DESC LIMIT 1), '')
        FROM live CROSS JOIN orchestration_v2_projection_threads t ON t.thread_id = live.thread_id
        JOIN orchestration_v2_projection_runs r ON r.thread_id = t.thread_id
             AND r.ordinal = (SELECT max(latest.ordinal) FROM orchestration_v2_projection_runs latest
                              WHERE latest.thread_id = t.thread_id AND latest.status <> 'queued')
        LEFT JOIN orchestration_v2_projection_provider_threads p ON p.provider_thread_id = r.provider_thread_id
        LEFT JOIN projection_projects project ON project.project_id = t.project_id
        WHERE t.deleted_at IS NULL AND t.archived_at IS NULL
        """;

    /// <summary>Threads with a run that has not ended, those in <paramref name="threads"/>, and those of the native <paramref name="sessions"/>.</summary>
    public static List<T3Session> Read(string path, IReadOnlyCollection<string> threads, IReadOnlyCollection<string> sessions)
    {
        var query = $"WITH live(thread_id) AS ({Live}{(sessions.Count > 0 ? HookThreads : "")}) {Query}";
        string[] values = sessions.Count > 0 ? [JsonSerializer.Serialize(threads), JsonSerializer.Serialize(sessions)] : [JsonSerializer.Serialize(threads)];
        var environment = EnvironmentId(Path.Combine(Path.GetDirectoryName(path)!, "environment-id"));
        return T3Titles.ReadRows(path, query, values).Select(row =>
        {
            var active = row[6] is "preparing" or "starting" or "running" or "waiting";
            var status = active ? row[8].Length > 0 ? AgentStatus.NeedsYou : AgentStatus.Working : AgentStatus.Done;
            var agent = row[3].StartsWith("codex", StringComparison.OrdinalIgnoreCase) ? "codex"
                : row[3].StartsWith("claude", StringComparison.OrdinalIgnoreCase) ? "claude" : row[3];
            var since = DateTime.TryParse(row[7], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at)
                ? at : DateTime.UtcNow;
            return new T3Session(row[0], row[1].Length > 0 ? row[1] : "t3:" + row[0], row[2], agent, row[4].Trim(), row[5], status, since,
                status != AgentStatus.NeedsYou ? "" : row[8] == "user_input" ? L.T("agents.t3-code-is-waiting-for-your") : L.T("agents.t3-code-needs-your-permission"),
                ThreadLink(environment, row[0]));
        }).ToList();
    }

    static (string Path, DateTime Written, string Id) _environment;

    /// <summary>T3's environment id, the first path component of a thread link (not its project or native provider session id). Read
    /// again only when the file changes: sessions are read up to once a second while an agent works. Empty when it is unavailable,
    /// and a link then only focuses the app.</summary>
    static string EnvironmentId(string file)
    {
        try
        {
            var written = File.GetLastWriteTimeUtc(file);
            if (_environment.Path == file && _environment.Written == written) return _environment.Id;
            _environment = (file, written, File.ReadAllText(file).Trim());
            return _environment.Id;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    /// <summary>Only locally constructed thread links go to the Windows protocol handler.</summary>
    internal static string ThreadLink(string environment, string thread) =>
        Guid.TryParseExact(environment, "D", out _) && Guid.TryParseExact(thread, "D", out _)
            ? $"t3code://threads/{environment}/{thread}" : "";
}

/// <summary>
/// SQLite writes its WAL as well as the main file. Coalesce their notifications to at most one read per second;
/// no recurring poll and no UI-thread I/O. Watching the parent also discovers a later T3 install or database migration.
/// </summary>
internal sealed class T3SessionWatch
{
    readonly Action<List<T3Session>, nint> _changed;
    readonly Func<IReadOnlyCollection<string>> _hookSessions;
    /// <summary>Threads seen running: a read keeps returning them when they are done. Only used by the read.</summary>
    readonly HashSet<string> _seen = [];
    readonly Timer _timer;
    readonly object _gate = new();
    FileSystemWatcher? _watcher;
    Process? _app;
    bool _scheduled, _reading, _dirty, _failed;
    string _health = "initializing";
    public string Health => Volatile.Read(ref _health);

    /// <param name="hookSessions">Any thread: the ids of sessions that hooks reported and no T3 thread claimed yet.</param>
    public T3SessionWatch(Action<List<T3Session>, nint> changed, Func<IReadOnlyCollection<string>> hookSessions)
    {
        _changed = changed;
        _hookSessions = hookSessions;
        _timer = new(_ => Read());
        Schedule(0);
    }

    void Schedule(int delay = 1000)
    {
        lock (_gate)
        {
            _dirty = true;
            if (_scheduled || _reading) return;
            _scheduled = true;
            _timer.Change(delay, Timeout.Infinite);
        }
    }

    void WatchFiles()
    {
        var dir = T3Titles.DataDir;
        while (!Directory.Exists(dir)) dir = Path.GetDirectoryName(dir)!;
        if (_watcher?.Path == dir) return;
        _watcher?.Dispose();
        _watcher = new(dir, dir == T3Titles.DataDir ? "statev2.sqlite*" : "*")
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.DirectoryName,
        };
        void Changed(object sender, FileSystemEventArgs e)
        {
            // Reading SQLite can touch its shared-memory file. It contains no new session data.
            if (dir != T3Titles.DataDir || e.Name is "statev2.sqlite" or "statev2.sqlite-wal") Schedule();
        }
        _watcher.Changed += Changed;
        _watcher.Created += Changed;
        _watcher.Deleted += Changed;
        _watcher.Renamed += (sender, e) => Changed(sender, e);
        _watcher.Error += (_, _) => Schedule();
        _watcher.EnableRaisingEvents = true;
    }

    nint AppWindow()
    {
        if (_app is not null)
        {
            if (!_app.HasExited) { _app.Refresh(); return _app.MainWindowHandle; }
            _app.Dispose();
            _app = null;
        }
        foreach (var name in new[] { "T3 Code (Beta)", "T3 Code", "t3code" })
            foreach (var p in Process.GetProcessesByName(name))
            {
                try
                {
                    if (_app is null && p.MainWindowHandle != 0)
                    {
                        p.EnableRaisingEvents = true;
                        p.Exited += (_, _) => Schedule();
                        _app = p;
                    }
                }
                catch (InvalidOperationException) { /* exited during discovery */ }
                finally { if (p != _app) p.Dispose(); }
            }
        return _app?.MainWindowHandle ?? 0;
    }

    void Read()
    {
        lock (_gate) { _scheduled = false; _reading = true; _dirty = false; }
        try
        {
            WatchFiles();
            var window = AppWindow();
            var sessions = window == 0 ? [] : T3Sessions.Read(Path.Combine(T3Titles.DataDir, "statev2.sqlite"), _seen, _hookSessions());
            foreach (var s in sessions) _seen.Add(s.Thread);
            Volatile.Write(ref _health, window == 0 ? "inactive" : File.Exists(Path.Combine(T3Titles.DataDir, "statev2.sqlite")) ? "ready" : "unavailable");
            _changed(sessions, window);
            _failed = false;
        }
        catch (Exception ex)
        {
            Volatile.Write(ref _health, "unavailable");
            if (!_failed) Log.Warn("Reading T3 Code sessions failed", ex);
            _failed = true;
        }
        finally
        {
            lock (_gate)
            {
                _reading = false;
                if (_dirty) { _scheduled = true; _timer.Change(1000, Timeout.Infinite); }
            }
        }
    }
}
