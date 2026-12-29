using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using QNotch.Core;
using QNotch.Modules;
using QNotch.Modules.Agents;
using QNotch.Shell;

/// <summary>
/// What a working session is doing (spec/agents.md): hook input as the agent sends it, through the hook's own line and the module's own event
/// handling, to the row's second line. No pipe, no window of the user's, no hook file.
/// </summary>
static class AgentActivityChecks
{
    const string Todos = """{"todos":[{"content":"Read the file","status":"completed","activeForm":"Reading the file"},{"content":"Change the file","status":"in_progress","activeForm":"Changing the file"},{"content":"Run the tests","status":"pending","activeForm":"Running the tests"}]}""";
    const string AllDone = """{"todos":[{"content":"Read the file","status":"completed"},{"content":"Change the file","status":"completed"},{"content":"Run the tests","status":"completed"}]}""";
    const string ReadParser = """{"file_path":"/code/api/src/Parser.cs"}""";

    public static void Run()
    {
        Examples();
        Tools();
        Plans();
        Texts();
        Statuses();
        Wire();
        T3();
        Elsewhere();
    }

    /// <summary>Every row of the contract's Examples table, in its order.</summary>
    static void Examples()
    {
        Line("Reading Parser.cs · Working", Use("Read", ReadParser));
        Line("Editing Parser.cs · Working", Use("Edit", """{"file_path":"C:\\code\\api\\Parser.cs"}"""));
        Line("Run the tests · Working", Use("Bash", """{"command":"npm test","description":"Run the tests"}"""));
        Line("Running a command · Working", Use("Bash", """{"command":"npm test"}"""));
        Line("Using github · Working", Use("mcp__github__create_issue"));
        Line("Using Read · Working", Use("Read"));
        Line("Step 2 of 3 · Changing the file · Working", Use("TodoWrite", Todos));
        Line("Step 2 of 3 · Changing the file · Working", Use("TodoWrite", Todos), Use("Edit", """{"file_path":"/code/a.txt"}"""));
        Line("Searching the project · Working", Use("TodoWrite", AllDone), Use("Grep"));
        Line("Done just now", Use("Read", ReadParser), Event("Stop"));
        Line("Working", Use("Read", ReadParser), Event("UserPromptSubmit"));
    }

    static void Tools()
    {
        Line("Editing a.cs · Working", Use("MultiEdit", """{"file_path":"/code/a.cs"}"""));
        Line("Editing a.cs · Working", Use("Write", """{"file_path":"a.cs"}"""));
        Line("Editing plot.ipynb · Working", Use("NotebookEdit", """{"notebook_path":"/code/plot.ipynb"}"""));
        Line("Using NotebookEdit · Working", Use("NotebookEdit", """{"file_path":"/code/plot.ipynb"}"""));
        Line("Searching the project · Working", Use("Glob"));
        Line("Browsing the web · Working", Use("WebSearch"));
        Line("Browsing the web · Working", Use("WebFetch"));
        Line("List files · Working", Use("PowerShell", """{"description":"List files"}"""));
        Line("Running a command · Working", Use("Bash", """{"description":""}"""));
        Line("Running a command · Working", Use("Bash", """{"description":5}"""));
        Line("Find the parser · Working", Use("Task", """{"description":"Find the parser"}"""));
        Line("Running a subagent · Working", Use("Agent"));
        Line("Using Skill · Working", Use("Skill", """{"description":"not shown"}"""));
        foreach (var path in new[] { "\"\"", "\"/code/dir/\"", "null", "7" }) Line("Using Write · Working", Use("Write", $$"""{"file_path":{{path}}}"""));
        Line("Using claude_ai_Docs · Working", Use("mcp__claude_ai_Docs__get_file"));
        Line("Using mcp__github · Working", Use("mcp__github"));
        // Neither of these two is an activity: the one before stays, or the session waits.
        Line("Reading Parser.cs · Working", Use("Read", ReadParser), Use("TodoWrite", AllDone));
        Line("Which one?", Use("Read", ReadParser), Use("AskUserQuestion", """{"questions":[{"question":"Which one?"}]}"""));
        // It stays after its tool ended, until the next one.
        Line("Reading Parser.cs · Working", Use("Read", ReadParser), Event("PostToolUse", "Read", ReadParser));
        Line("Editing b.cs · Working", Use("Read", ReadParser), Use("Edit", """{"file_path":"b.cs"}"""));
    }

    static void Plans()
    {
        static string List(params string[] items) => Use("TodoWrite", $$"""{"todos":[{{string.Join(',', items)}}]}""");
        const string done = """{"content":"a","status":"completed"}""", next = """{"content":"b","status":"pending"}""", now = """{"content":"Change it","status":"in_progress"}""";
        Line("Step 1 of 2 · Change it · Working", List(now, next));
        Line("Change it · Working", List(now)); // one item is no step
        Line("Change it · Working", List("""{"content":"Change it","status":"in_progress","activeForm":""}"""));
        Line("Step 1 of 2 · Change it · Working", List(now, """{"content":"Second","status":"in_progress","activeForm":"Doing the second"}"""));
        Line("Step 2 of 2 · Using Skill · Working", List(done, next), Use("Skill"));
        // The tool's activity goes on underneath: it shows once no item is in progress.
        Line("Step 2 of 2 · Reading Parser.cs · Working", List(done, now), Use("Read", ReadParser), List(done, next));
        // The newest list replaces the one before; an empty one, or none at all, removes the plan.
        Line("Step 3 of 3 · Working", List(done, now), List(done, done, next));
        Line("Working", Use("TodoWrite", Todos), List());
        Line("Working", Use("TodoWrite", Todos), Use("TodoWrite", """{"todos":"none"}"""));
        Line("Working", Use("TodoWrite", Todos), Use("TodoWrite"));
        // It stays across turns, and goes when the session starts, resumes or ends.
        Line("Done just now", Use("TodoWrite", Todos), Event("Stop"));
        Line("Step 2 of 3 · Changing the file · Working", Use("TodoWrite", Todos), Event("Stop"), Event("UserPromptSubmit"));
        Line("Working", Use("TodoWrite", Todos), Event("SessionStart"), Event("UserPromptSubmit"));
        Line("Working", Use("TodoWrite", Todos), Event("SessionEnd"), Event("SessionStart"), Event("UserPromptSubmit"));
    }

    static void Texts()
    {
        static string Bash(string description) => Use("Bash", JsonSerializer.Serialize(new { description }));
        Line(new string('x', 80) + " · Working", Bash(new('x', 80)));
        Line(new string('x', 80) + "… · Working", Bash(new('x', 81)));
        Line("Reading " + new string('x', 80) + "… · Working", Use("Read", $$"""{"file_path":"/code/{{new string('x', 90)}}.cs"}"""));
        Line("one two three four · Working", Bash("one\ntwo\r\nthree\rfour"));
        // Characters as the reader counts them: 80 flags stay whole, the 81st is cut.
        var flags = string.Concat(Enumerable.Repeat("🇭🇺", 80));
        Line(flags + " · Working", Bash(flags));
        Line(flags + "… · Working", Bash(flags + "🇭🇺"));
        Line("Use {0} · Working", Bash("Use {0}"));
        Line("Reading {0}.cs · Working", Use("Read", """{"file_path":"/code/{0}.cs"}"""));
        Line("Running a command · Working", Bash(" \n "));
        // Half of a surrogate pair cannot be read as text. The event still counts.
        Line("Running a command · Working", Use("Bash", """{"description":"\ud83d"}"""));
        var long2 = new string('y', 200);
        Line("Step 1 of 2 · " + new string('y', 80) + "… · Working", Use("TodoWrite", $$"""{"todos":[{"content":"a","status":"in_progress","activeForm":"{{long2}}"},{"content":"b","status":"pending"}]}"""));
        var once = AgentActivity.Clean(new string('z', 79) + "\r\n" + long2)!;
        Require(once == new string('z', 79) + " …" && AgentActivity.Clean(once) == once, "cleaning twice changes the text");
    }

    static void Statuses()
    {
        // Needs you shows neither part, and the plan is there again when the session works on.
        var ask = Event("Notification", more: ""","message":"Claude needs your permission to use Edit","notification_type":"permission_prompt" """);
        Line("Claude needs your permission to use Edit", Use("TodoWrite", Todos), Use("Edit", """{"file_path":"a.cs"}"""), ask);
        Line("Step 2 of 3 · Changing the file · Working", Use("TodoWrite", Todos), Use("Edit", """{"file_path":"a.cs"}"""), ask, Event("PostToolUse", "Edit"));
        // The activity is forgotten when it stops working, whatever a subagent does meanwhile.
        Line("Working", Use("Edit", """{"file_path":"a.cs"}"""), ask, Use("Read", ReadParser), Event("PostToolUse", "Edit"));
        Line("Ready", Use("Read", ReadParser), Event("SessionStart"));
        Line("Done just now", Use("Read", ReadParser), Event("Notification", more: ""","notification_type":"idle_prompt" """));
        // An event that comes late changes nothing.
        var (module, state) = Module();
        Send(module, Event("UserPromptSubmit"));
        var late = Hook(Use("Read", ReadParser));
        Send(module, Use("Grep"));
        module.Apply(late with { At = 1 });
        Require(End(state) == "Searching the project · Working", "a late event replaced the activity");
    }

    static void Wire()
    {
        // What the hook sends: only small values, only for a tool that starts.
        using (var line = JsonDocument.Parse(AgentHook.Line(Json(Use("Write", $$"""{"file_path":"/code/a.cs","content":"{{new string('c', 5000)}}"}""")), false)))
        {
            Require(line.RootElement.GetProperty("detail").GetString() == "a.cs" && line.RootElement.GetRawText().Length < 600, "the hook line of a Write");
            Require(!line.RootElement.TryGetProperty("planSteps", out _), "a Write sent a plan");
        }
        using (var line = JsonDocument.Parse(AgentHook.Line(Json(Use("TodoWrite", Todos)), false)))
        {
            var e = line.RootElement;
            Require(e.GetProperty("planSteps").GetInt32() == 3 && e.GetProperty("planDone").GetInt32() == 1 && e.GetProperty("planNow").GetString() == "Changing the file", "the hook line of a TodoWrite");
        }
        using (var line = JsonDocument.Parse(AgentHook.Line(Json(Event("PostToolUse", "Read", ReadParser)), false)))
            Require(!line.RootElement.TryGetProperty("detail", out _), "a tool that ended sent its file");

        // A line from an older hook has no new field: its events count as before, and its TodoWrite is not an empty plan.
        AgentEvent Old(string tool) => AgentsModule.Parse($$"""{"agent":"claude","event":"PreToolUse","session":"s","cwd":"C:\\code\\api","tool":"{{tool}}","hwnd":0,"at":{{DateTime.UtcNow.Ticks}}}""")!;
        var (module, state) = Module();
        module.Apply(Old("Edit"));
        Require(state.Sessions.Single() is { Status: AgentStatus.Working, Name: "api" } && End(state) == "Using Edit · Working", "an older hook's event");
        Send(module, Use("TodoWrite", Todos));
        module.Apply(Old("TodoWrite"));
        Require(End(state) == "Step 2 of 3 · Changing the file · Working", "an older hook removed the plan");
        // An app that does not know the fields skips them, as this one skips a field of a later hook.
        Require(AgentsModule.Parse("""{"agent":"claude","event":"Stop","session":"s","cwd":"","later":{"a":[1]},"at":1}""") is { Event: "Stop" }, "an unknown field");

        // Any process of the user can write to the pipe: its texts are cut here too.
        module.Apply(Old("Bash") with { Detail = "a\nb" + new string('c', 500) });
        Require(state.Sessions.Single().Activity == "a b" + new string('c', 77) + "…", "a text from the pipe was not cut");

        // Codex runs the same events; a tool that is not in the table shows its name.
        module.Apply(AgentsModule.Parse(Encoding.UTF8.GetString(AgentHook.Line(Json(Use("apply_patch")), codex: true)))! with { Session = "c" });
        Require(AgentsViews.Meta(state.Sessions.Single(s => s.Id == "c"), doing: true) == "Codex · Using apply_patch · Working", "a Codex tool");
    }

    /// <summary>T3 Code owns the status of its rows and the hooks say what they do. A tool event changes nothing but the row.</summary>
    static void T3()
    {
        var (module, state) = Module();
        T3Session Thread(AgentStatus status, string session = "s") => new("thread", session, "run", "claude", "Title", @"C:\code\api", status, DateTime.UtcNow, status == AgentStatus.NeedsYou ? "T3 Code needs your permission" : "");
        string Row() => AgentsViews.Meta(state.Sessions.Single(), doing: true);
        module.ApplyT3([Thread(AgentStatus.Working)], 0);
        int changed = 0, doing = 0;
        state.Changed += () => changed++;
        state.DoingChanged += _ => doing++;
        Send(module, Use("Read", ReadParser));
        Require(Row() == "T3 Code · api · Reading Parser.cs · Working" && (changed, doing) == (0, 1), $"a T3 row: {Row()}, {changed} full updates, {doing} of the row");
        Send(module, Use("Read", ReadParser));
        Require((changed, doing) == (0, 1), "the same activity updated the row");
        Send(module, Use("TodoWrite", Todos));
        Require(Row() == "T3 Code · api · Step 2 of 3 · Changing the file · Working", Row());
        module.ApplyT3([Thread(AgentStatus.NeedsYou)], 0);
        Require(Row() == "T3 Code · api · T3 Code needs your permission", Row());
        // The status comes after the hooks: a tool seen before "working" is there with it.
        doing = 0;
        Send(module, Use("TodoWrite", """{"todos":[]}"""));
        Send(module, Use("Grep"));
        Require(doing == 0, "a row that does not work was updated");
        module.ApplyT3([Thread(AgentStatus.Working)], 0);
        Require(Row() == "T3 Code · api · Searching the project · Working", Row());
        module.ApplyT3([Thread(AgentStatus.Done)], 0);
        module.ApplyT3([Thread(AgentStatus.Working)], 0);
        Require(Row() == "T3 Code · api · Working", Row());
        // Another agent session takes the thread over: the plan was the old one's.
        Send(module, Use("TodoWrite", Todos));
        module.ApplyT3([Thread(AgentStatus.Working, "other")], 0);
        Send(module, Use("Read", ReadParser)); // the old one's hook, late
        Require(Row() == "T3 Code · api · Working", Row());

        // The hooks can be there before T3 names the session: what they said moves to the thread's row.
        (module, state) = Module();
        module.ApplyT3([Thread(AgentStatus.Working, "t3:thread")], 0);
        Send(module, Use("TodoWrite", Todos));
        Require(state.Sessions.Count == 2, "the hook has no row of its own");
        module.ApplyT3([Thread(AgentStatus.Working)], 0);
        Require(Row() == "T3 Code · api · Step 2 of 3 · Changing the file · Working", Row());
    }

    /// <summary>Only the row says it: not the pill, its cells, Search or a consumer.</summary>
    static void Elsewhere()
    {
        var (module, state) = Module();
        Send(module, Event("UserPromptSubmit"));
        var (pill, cells) = (state.PillText, state.Cells.Value);
        Send(module, Use("TodoWrite", Todos));
        Send(module, Use("Read", """{"file_path":"/code/secret-plan.txt"}"""));
        Require(state.PillText == pill && pill == "1 working" && ReferenceEquals(state.Cells.Value, cells), "the pill changed with a tool");
        Require(AgentsViews.Meta(state.Sessions.Single()) == "Working", "Search shows the activity");
        var identity = new QNotch.Core.Consumers.ConsumerIdentity(new SettingsStore { ReadOnly = true });
        var json = JsonSerializer.Serialize(AgentsProjection.Capture(state, identity, true, "listening", "inactive"));
        Require(!json.Contains("Changing") && !json.Contains("secret-plan"), "a consumer sees the activity");
    }

    /// <summary>The tab behind another one or in a closed panel does nothing with a new activity until it shows. While it shows, a T3 Code row changes its line only. Needs the app's styles.</summary>
    public static void Tab()
    {
        var (module, state) = Module();
        module.ApplyT3([new("thread", "s", "run", "claude", "Title", @"C:\code\api", AgentStatus.Working, DateTime.UtcNow, "")], 0);
        var tab = new AgentsTab(module, state);
        var rows = (StackPanel)((ScrollViewer)tab.Children[0]).Content;
        string Shown() => ((TextBlock)((StackPanel)((Grid)((Border)rows.Children[0]).Child).Children[1]).Children[1]).Text;
        using var window = new HwndSource(new HwndSourceParameters("QNotch agent activity check", 80, 60)
        { PositionX = -20000, PositionY = 0, WindowStyle = unchecked((int)0x90000000), ExtendedWindowStyle = 0x08000080 }); // popup, visible; no activation, tool window
        var slot = new Border { Child = tab, Visibility = Visibility.Hidden };
        window.RootVisual = slot;
        var row = rows.Children[0];
        Send(module, Use("Read", ReadParser));
        Require(rows.Children[0] == row && Shown() == "T3 Code · api · Working", "the hidden tab drew an activity");
        slot.Visibility = Visibility.Visible;
        Require(Shown() == "T3 Code · api · Reading Parser.cs · Working", $"the tab shows without the newest activity: {Shown()}");
        row = rows.Children[0];
        Send(module, Use("TodoWrite", Todos));
        Require(rows.Children[0] == row && Shown() == "T3 Code · api · Step 2 of 3 · Changing the file · Working", $"the shown row: {Shown()}");
        // A row of hooks alone is drawn again with its session.
        slot.Visibility = Visibility.Hidden;
        state.Sessions.Clear();
        state.Raise();
        Send(module, Use("Read", ReadParser));
        Require(rows.Children[0] == row, "the hidden tab made its rows again");
        slot.Visibility = Visibility.Visible;
        Require(Shown() == "Reading Parser.cs · Working", Shown());
    }

    // ---------- the way of an event ----------

    static string Event(string name, string? tool = null, string? input = null, string more = "") =>
        $$"""{"session_id":"s","cwd":"C:\\code\\api","hook_event_name":"{{name}}"{{(tool is null ? "" : $",\"tool_name\":\"{tool}\"")}}{{(input is null ? "" : ",\"tool_input\":" + input)}}{{more}}}""";

    static string Use(string tool, string input = "{}") => Event("PreToolUse", tool, input);

    static JsonElement Json(string input) { using var doc = JsonDocument.Parse(input); return doc.RootElement.Clone(); }

    /// <summary>Hook input to the event the app gets: the hook's line, read as the pipe's reader does.</summary>
    static AgentEvent Hook(string input) => AgentsModule.Parse(Encoding.UTF8.GetString(AgentHook.Line(Json(input), codex: false)))!;

    static void Send(AgentsModule module, string input) => module.Apply(Hook(input));

    static string End(AgentsState state) => AgentsViews.Meta(state.Sessions.Single(), doing: true);

    /// <summary>One session that is working, then the events in order: the whole second line (it has no title, so nothing stands before).</summary>
    static void Line(string expected, params string[] events)
    {
        var (module, state) = Module();
        Send(module, Event("UserPromptSubmit"));
        foreach (var e in events) Send(module, e);
        Require(End(state) == expected, $"expected \"{expected}\", got \"{End(state)}\" after {string.Join(" ", events)}");
        // With a title the folder comes first.
        state.Sessions.Single().Title = "Title";
        Require(End(state) == "api · " + expected, End(state));
    }

    /// <summary>The module with read-only settings, no sounds and a shell that shows nothing. Initialize does not run: no pipe and no watcher.</summary>
    static (AgentsModule, AgentsState) Module()
    {
        var module = new AgentsModule();
        void Set(string field, object value) => typeof(AgentsModule).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(module, value);
        Set("_ctx", new ModuleContext
        {
            Bus = new EventBus(Dispatcher.CurrentDispatcher), Dispatcher = Dispatcher.CurrentDispatcher, Settings = new SettingsStore { ReadOnly = true }, Cards = new(), Tabs = new(),
            SettingsSections = new(), Segments = new(), Search = new(), Shell = DispatchProxy.Create<IShell, QuietShell>(), Hotkeys = null!, Shortcuts = null!, Sounds = null!,
        });
        Set("_cfg", new AgentsConfig { SoundDone = false, SoundNeedsYou = false });
        Set("_titlesPending", true); // the titles come from the user's own apps: never read here
        return (module, (AgentsState)typeof(AgentsModule).GetField("_st", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(module)!);
    }

    public class QuietShell : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            method!.ReturnType is { IsValueType: true } t && t != typeof(void) ? Activator.CreateInstance(t) : null;
    }

    static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
}
