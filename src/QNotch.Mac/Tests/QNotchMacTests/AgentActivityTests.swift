import AppKit
import XCTest
@testable import QNotchMacCore
@testable import QNotchMac

/// What a working session is doing (spec/agents.md): hook input through the real `AgentEvent.from`, the wire JSON and `AgentBoard.apply`,
/// to the text of the row's second line.
final class AgentActivityTests: XCTestCase {
    private var board = AgentBoard()
    private var clock = 0.0

    /// One hook run: its stdin becomes an event, the event one JSON line, and the app applies what it decodes.
    @discardableResult
    private func hook(_ event: String, _ tool: String? = nil, _ input: Any? = nil, session: String = "s", at: Double? = nil,
                      codex: Bool = false, extra: [String: Any] = [:]) throws -> AgentEvent {
        clock += 1
        var json: [String: Any] = ["hook_event_name": event, "session_id": session, "cwd": "/code/api"]
        json["tool_name"] = tool
        json["tool_input"] = input
        json.merge(extra) { $1 }
        let made = try XCTUnwrap(AgentEvent.from(hookInput: try JSONSerialization.data(withJSONObject: json), codex: codex, pid: nil, link: nil, at: at ?? clock))
        let read = try JSONDecoder().decode(AgentEvent.self, from: try JSONEncoder().encode(made))
        XCTAssertEqual(read, made)
        board.apply(read)
        return made
    }

    private func line(_ session: String = "s") throws -> String {
        AgentsModule.meta(try XCTUnwrap(board.sessions.first { $0.id == session }), doing: true)
    }

    /// Starts over with a session that is working.
    private func working() throws {
        (board, clock) = (AgentBoard(), 0)
        try hook("UserPromptSubmit")
        XCTAssertEqual(try line(), "Working")
    }

    private func todo(_ content: Any?, _ status: String, _ active: Any? = nil) -> [String: Any] {
        var item: [String: Any] = ["status": status]
        item["content"] = content
        item["activeForm"] = active
        return item
    }

    private func plan(_ first: String, _ second: String, _ third: String) -> [String: Any] {
        ["todos": [todo("Read the file", first, "Reading the file"), todo("Change the file", second, "Changing the file"),
                   todo("Run the tests", third, "Running the tests")]]
    }

    // MARK: Examples, one per row of the contract's table

    func testExampleRead() throws {
        try working()
        try hook("PreToolUse", "Read", ["file_path": "/code/api/src/Parser.cs"])
        XCTAssertEqual(try line(), "Reading Parser.cs · Working")
    }

    func testExampleEditWithABackslashPath() throws {
        try working()
        try hook("PreToolUse", "Edit", ["file_path": #"C:\code\api\Parser.cs"#])
        XCTAssertEqual(try line(), "Editing Parser.cs · Working")
    }

    func testExampleCommandWithADescription() throws {
        try working()
        try hook("PreToolUse", "Bash", ["command": "npm test", "description": "Run the tests"])
        XCTAssertEqual(try line(), "Run the tests · Working")
    }

    func testExampleCommandWithoutADescription() throws {
        try working()
        try hook("PreToolUse", "Bash", ["command": "npm test"])
        XCTAssertEqual(try line(), "Running a command · Working")
    }

    func testExampleMcpTool() throws {
        try working()
        try hook("PreToolUse", "mcp__github__create_issue", [String: Any]())
        XCTAssertEqual(try line(), "Using github · Working")
    }

    func testExampleReadWithoutAPath() throws {
        try working()
        try hook("PreToolUse", "Read", [String: Any]())
        XCTAssertEqual(try line(), "Using Read · Working")
    }

    func testExamplePlan() throws {
        try working()
        try hook("PreToolUse", "TodoWrite", plan("completed", "in_progress", "pending"))
        XCTAssertEqual(try line(), "Step 2 of 3 · Changing the file · Working")
    }

    func testExampleAToolDoesNotReplaceTheItemInProgress() throws {
        try working()
        try hook("PreToolUse", "TodoWrite", plan("completed", "in_progress", "pending"))
        try hook("PreToolUse", "Edit", ["file_path": "/code/a.txt"])
        XCTAssertEqual(try line(), "Step 2 of 3 · Changing the file · Working")
    }

    func testExampleACompletedPlanLeavesTheTool() throws {
        try working()
        try hook("PreToolUse", "TodoWrite", plan("completed", "completed", "completed"))
        try hook("PreToolUse", "Grep", [String: Any]())
        XCTAssertEqual(try line(), "Searching the project · Working")
    }

    func testExampleStop() throws {
        try working()
        try hook("PreToolUse", "Read", ["file_path": "/code/api/src/Parser.cs"])
        try hook("Stop")
        XCTAssertEqual(try line(), "Done just now")
    }

    func testExampleANewTurn() throws {
        try working()
        try hook("PreToolUse", "Read", ["file_path": "/code/api/src/Parser.cs"])
        try hook("UserPromptSubmit")
        XCTAssertEqual(try line(), "Working")
    }

    // MARK: The rest of the table

    func testEveryOtherTool() throws {
        let long = String(repeating: "t", count: 90) // a tool's or server's name is not text the agent wrote: it is not cut
        let rows: [(String, [String: Any], String)] = [
            ("MultiEdit", ["file_path": "/a/b.swift"], "Editing b.swift"), ("Write", ["file_path": "b.swift"], "Editing b.swift"),
            ("NotebookEdit", ["notebook_path": "/a/n.ipynb"], "Editing n.ipynb"), ("NotebookEdit", ["file_path": "/a/n.ipynb"], "Using NotebookEdit"),
            ("Edit", ["file_path": ""], "Using Edit"), ("Read", ["file_path": 3], "Using Read"), ("Read", ["file_path": "/a/b/"], "Using Read"),
            ("Glob", [:], "Searching the project"), ("WebSearch", [:], "Browsing the web"), ("WebFetch", [:], "Browsing the web"),
            ("PowerShell", ["description": "List files"], "List files"), ("Bash", ["description": ""], "Running a command"),
            ("Bash", ["description": 5], "Running a command"),
            ("Agent", ["description": "Review the diff"], "Review the diff"), ("Task", [:], "Running a subagent"),
            ("mcp__claude_ai_Drive__read_file", [:], "Using claude_ai_Drive"), ("mcp__name", [:], "Using mcp__name"), ("Read", ["file_path": #"C:\a\"#], "Using Read"),
            ("Bash", ["description": " \n "], "Running a command"), ("mcp__" + long + "__x", [:], "Using " + long), (long, [:], "Using " + long), ("Skill", [:], "Using Skill"), ("apply_patch", [:], "Using apply_patch")
        ]
        for (tool, input, activity) in rows {
            try working()
            try hook("PreToolUse", tool, input)
            XCTAssertEqual(try line(), activity + " · Working", "\(tool) \(input)")
        }
        try hook("PostToolUse", "Read", ["file_path": "/a/other.txt"])
        XCTAssertEqual(try line(), "Using apply_patch · Working", "Only the next PreToolUse replaces an activity")
    }

    func testAgentTextIsOneLineOfAtMostEightyCharacters() throws {
        try working()
        let exact = String(repeating: "👩‍💻", count: 80) // counted as a reader sees them
        try hook("PreToolUse", "Bash", ["description": exact])
        XCTAssertEqual(try line(), exact + " · Working")
        let sent = try hook("PreToolUse", "Bash", ["description": exact + "x"])
        XCTAssertEqual(try line(), exact + "… · Working")
        XCTAssertEqual(sent.subject, exact + "…", "The text is cut before it goes over the socket")
        try hook("PreToolUse", "Bash", ["description": "Run\nthe\r\ntests {0}"])
        XCTAssertEqual(try line(), "Run the tests {0} · Working")
        try hook("PreToolUse", "Read", ["file_path": "/a/" + String(repeating: "n", count: 90)])
        XCTAssertEqual(try line(), "Reading " + String(repeating: "n", count: 80) + "… · Working")
        try hook("PreToolUse", "TodoWrite", ["todos": [todo(nil, "in_progress", "Fix\n" + String(repeating: "a", count: 90))]])
        XCTAssertEqual(try line(), "Fix " + String(repeating: "a", count: 76) + "… · Working")
    }

    // MARK: Plan

    func testPlanRules() throws {
        try working()
        try hook("PreToolUse", "Read", ["file_path": "/a/b.txt"])
        try hook("PreToolUse", "TodoWrite", plan("pending", "pending", "pending"))
        XCTAssertEqual(try line(), "Step 1 of 3 · Reading b.txt · Working", "With no item in progress the activity is the tool's")
        try hook("PreToolUse", "TodoWrite", ["todos": [todo("Only", "in_progress")]])
        XCTAssertEqual(try line(), "Only · Working", "One item has no step, and its content stands in for a missing activeForm")
        try hook("PreToolUse", "TodoWrite", ["todos": [todo("First", "in_progress", ""), todo("Second", "in_progress", "Doing the second")]])
        XCTAssertEqual(try line(), "Step 1 of 2 · First · Working", "The first item in progress, by its content when activeForm is empty")
        try hook("PreToolUse", "TodoWrite", ["todos": [todo("First", "in_progress", "  ")]])
        XCTAssertEqual(try line(), "First · Working", "Only spaces count as empty")
        try hook("PreToolUse", "TodoWrite", ["todos": [todo(nil, "in_progress"), todo("Second", "pending")]])
        XCTAssertEqual(try line(), "Step 1 of 2 · Reading b.txt · Working", "An item in progress with no text leaves the tool's activity")
        // The plan stays across turns; the tool's activity does not.
        try hook("PreToolUse", "TodoWrite", plan("completed", "pending", "pending"))
        try hook("Stop")
        XCTAssertEqual(try line(), "Done just now")
        try hook("UserPromptSubmit")
        XCTAssertEqual(try line(), "Step 2 of 3 · Working")
        for none in [["todos": [Any]()], ["todos": "x"], [:]] as [[String: Any]] {
            try hook("PreToolUse", "TodoWrite", plan("completed", "pending", "pending"))
            try hook("PreToolUse", "TodoWrite", none)
            XCTAssertEqual(try line(), "Working", "\(none) removes the plan")
        }
        try hook("PreToolUse", "TodoWrite", plan("completed", "pending", "pending"))
        try hook("SessionStart")
        XCTAssertEqual(try line(), "Ready")
        try hook("UserPromptSubmit")
        XCTAssertEqual(try line(), "Working", "A session that starts or resumes has no plan")
    }

    // MARK: Status

    func testASessionThatNeedsYouShowsNeitherPart() throws {
        try working()
        try hook("PreToolUse", "TodoWrite", plan("completed", "pending", "pending"))
        try hook("PreToolUse", "Bash", ["description": "Run the tests"])
        try hook("Notification", extra: ["notification_type": "permission_prompt", "message": "Claude needs your permission to use Bash"])
        XCTAssertEqual(try line(), "Claude needs your permission to use Bash")
        XCTAssertEqual(board.sessions.first?.doing, [])
        try hook("PostToolUse", "Bash")
        XCTAssertEqual(try line(), "Step 2 of 3 · Working", "The activity went when the session left working; the plan stays")
        try hook("PreToolUse", "Bash", ["description": "Run the tests"])
        try hook("PreToolUse", "AskUserQuestion", ["questions": [["question": "Which database?"]]])
        XCTAssertEqual(try line(), "Which database?")
        try hook("PostToolUse", "AskUserQuestion")
        XCTAssertEqual(try line(), "Step 2 of 3 · Working")
    }

    func testAToolThatStartsWhileTheSessionNeedsYouIsNotKept() throws {
        try working()
        try hook("Notification", extra: ["notification_type": "permission_prompt", "message": "Claude needs your permission to use Bash"])
        try hook("PreToolUse", "Read", ["file_path": "/a/subagent.txt"])
        XCTAssertEqual(try line(), "Claude needs your permission to use Bash")
        try hook("PostToolUse", "Bash")
        XCTAssertEqual(try line(), "Working")
    }

    func testClearingARowDropsItsPlan() throws {
        try working()
        try hook("PreToolUse", "TodoWrite", plan("completed", "pending", "pending"))
        try hook("Stop")
        board.remove("s")
        try hook("UserPromptSubmit")
        XCTAssertEqual(try line(), "Working")
        try hook("PreToolUse", "TodoWrite", plan("completed", "pending", "pending"))
        XCTAssertEqual(try line(), "Step 2 of 3 · Working")
    }

    func testOnlyTheRowShowsWhatASessionIsDoing() throws {
        try working()
        try hook("PreToolUse", "Edit", ["file_path": "/a/b.txt"])
        let session = try XCTUnwrap(board.sessions.first)
        XCTAssertEqual(AgentsModule.meta(session), "Working", "Search and picture themes")
        XCTAssertEqual(board.pillText, "1 working")
        XCTAssertEqual(board.pillDisplayText, "1 working")
        try hook("PreToolUse", "shell", ["command": ["ls"]], session: "c", codex: true)
        XCTAssertEqual(try line("c"), "Codex · Using shell · Working")
        XCTAssertEqual(AgentsModule.meta(session, doing: true, now: session.since.addingTimeInterval(6 * 60)), "Editing b.txt · Working for 6m")
    }

    func testAnOlderHooksEventStillApplies() throws {
        func old(_ event: String, _ tool: String, at: Double) throws {
            let line = #"{"agent":"claude","event":"\#(event)","session":"s","cwd":"/code/api","tool":"\#(tool)","at":\#(at)}"#
            let event = try JSONDecoder().decode(AgentEvent.self, from: Data(line.utf8))
            XCTAssertNil(event.subject)
            XCTAssertNil(event.plan)
            board.apply(event)
        }
        try old("PreToolUse", "Bash", at: 1)
        XCTAssertEqual(try line(), "Running a command · Working")
        try old("PreToolUse", "Read", at: 2)
        XCTAssertEqual(try line(), "Using Read · Working")
        try old("PreToolUse", "TodoWrite", at: 3)
        XCTAssertEqual(try line(), "Using Read · Working")
        clock = 3
        try hook("PreToolUse", "TodoWrite", plan("completed", "pending", "pending"))
        try old("PreToolUse", "TodoWrite", at: 5)
        XCTAssertEqual(try line(), "Step 2 of 3 · Using Read · Working", "Without plan fields the plan stays as it is")
        try old("Stop", "", at: 6)
        XCTAssertEqual(try line(), "Done just now")
    }

    // MARK: T3 Code

    func testAT3RowTakesActivityAndPlanFromHooks() throws {
        func thread(_ session: String, _ status: AgentStatus = .working) -> [T3Session] {
            [T3Session(thread: "t", session: session, run: "r", agent: "claude", title: "Fix the parser", cwd: "/code/api", status: status, since: Date(), message: "")]
        }
        _ = board.applyT3(thread("n1"))
        XCTAssertEqual(try line("n1"), "Working")
        try hook("PreToolUse", "TodoWrite", plan("completed", "pending", "pending"), session: "n1")
        try hook("PreToolUse", "Read", ["file_path": "/a/b.txt"], session: "n1")
        XCTAssertEqual(try line("n1"), "Step 2 of 3 · Reading b.txt · Working")
        try hook("PreToolUse", "Read", ["file_path": "/a/late.txt"], session: "n1", at: 1.5)
        XCTAssertEqual(try line("n1"), "Step 2 of 3 · Reading b.txt · Working", "Async hooks can arrive out of order")
        _ = board.applyT3(thread("n1", .needsYou))
        XCTAssertEqual(board.sessions.first?.doing, [])
        _ = board.applyT3(thread("n1"))
        XCTAssertEqual(try line("n1"), "Step 2 of 3 · Working", "T3 decides when the session leaves working")
        _ = board.applyT3(thread("n1", .needsYou))
        try hook("PreToolUse", "Read", ["file_path": "/a/early.txt"], session: "n1")
        XCTAssertEqual(board.sessions.first?.doing, [])
        _ = board.applyT3(thread("n1"))
        XCTAssertEqual(try line("n1"), "Step 2 of 3 · Reading early.txt · Working", "A hook can come before T3 says that the session works")
        try hook("PreToolUse", "Read", ["file_path": "/a/b.txt"], session: "n1")
        try hook("UserPromptSubmit", session: "n1")
        XCTAssertEqual(try line("n1"), "Step 2 of 3 · Working")

        // The thread goes on in another session, whose hooks came before T3 said so.
        try hook("UserPromptSubmit", session: "n2")
        try hook("PreToolUse", "Edit", ["file_path": "/a/c.txt"], session: "n2")
        _ = board.applyT3(thread("n2"))
        XCTAssertEqual(board.sessions.count, 1)
        XCTAssertEqual(try line("n1"), "Editing c.txt · Working")
        try hook("SessionEnd", session: "n1")
        XCTAssertEqual(try line("n1"), "Editing c.txt · Working", "The old session's end says nothing about the new one")
        try hook("PreToolUse", "TodoWrite", plan("completed", "in_progress", "pending"), session: "n2")
        XCTAssertEqual(try line("n1"), "Step 2 of 3 · Changing the file · Working")
        _ = board.applyT3(thread("n3"))
        XCTAssertEqual(try line("n1"), "Working", "A session whose hooks said nothing yet has neither part")
        try hook("PreToolUse", "TodoWrite", plan("completed", "in_progress", "pending"), session: "n3")
        XCTAssertEqual(try line("n1"), "Step 2 of 3 · Changing the file · Working")
        try hook("SessionEnd", session: "n3")
        XCTAssertEqual(try line("n1"), "Working")
    }

    func testAHookRowKeepsItsActivityWhenT3TakesItOver() throws {
        try working()
        try hook("PreToolUse", "Read", ["file_path": "/a/b.txt"])
        _ = board.applyT3([T3Session(thread: "t", session: "s", run: "r", agent: "claude", title: "T", cwd: "/code/api", status: .working, since: Date(), message: "")])
        XCTAssertEqual(try line(), "Reading b.txt · Working")
    }

    // MARK: The tab

    private final class Shell: ModuleShell {
        var segmentChanges = 0
        func peek(symbol: String, tint: NSColor, leading: String, trailing: String, seconds: TimeInterval?) -> PeekHandle? { nil }
        func tryOpenPanel(tab: String, linger: TimeInterval) -> Bool { false }
        func actionsChanged() {}
        func segmentsChanged() { segmentChanges += 1 }
        func searchResultsChanged() {}
        func selectTab(_ id: String) {}
        func summonSearch() {}
        func openSettings() {}
        func openSettings(section: String) {}
        func holdOpen() -> AnyObject { NSObject() }
        func closePanel() {}
        func dismissPanel() {}
    }

    /// A tool event reaches the shown tab, and nothing of the notch while the panel is closed. This checks what the module does to its
    /// views, not whether AppKit marks them for drawing: for views outside a window that depends on the macOS version.
    func testAToolEventRedrawsOnlyTheTabWhileItShows() throws {
        let diagnostics = Runtime.diagnostics
        Runtime.diagnostics = true
        defer { Runtime.diagnostics = diagnostics }
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent("activity-" + UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: directory) }
        let store = SettingsStore(directory: directory)
        var settings = AgentsSettings()
        (settings.soundNeedsYou, settings.soundDone) = (false, false) // No hardware listeners in the test.
        XCTAssertTrue(store.save("agents", settings))
        let shell = Shell(), registries = ModuleRegistries(), module = AgentsModule()
        registries.owner = "agents"
        module.initialize(ModuleContext(settings: store, registries: registries, shell: shell))
        registries.owner = nil
        defer { module.stop() }
        let tab = try XCTUnwrap(registries.tabs.items.first { $0.id == "agents" }).makeView()
        let pill = try XCTUnwrap(registries.segments.items.first { $0.id == "agents.pill" }).makeView()
        let count = try XCTUnwrap(pill.subviews.compactMap { $0 as? NSTextField }.first)
        func views(_ view: NSView) -> [NSView] { [view] + view.subviews.flatMap(views) }
        /// Building the tab again makes new rows.
        func row() throws -> NSView { try XCTUnwrap(views(tab).first { $0.accessibilityLabel()?.hasPrefix("api. ") == true }) }
        func apply(_ event: String, _ tool: String?, _ input: [String: Any], at: Double) throws {
            var json: [String: Any] = ["hook_event_name": event, "session_id": "s", "cwd": "/code/api", "tool_input": input]
            json["tool_name"] = tool
            module.apply(try XCTUnwrap(AgentEvent.from(hookInput: try JSONSerialization.data(withJSONObject: json), codex: false, pid: nil, link: nil, at: at)))
        }
        try apply("UserPromptSubmit", nil, [:], at: 1)
        XCTAssertEqual(count.stringValue, "1 working")
        module.setVisibility(panel: true, activeTab: "agents")
        XCTAssertEqual(try row().accessibilityLabel(), "api. Working")
        try apply("PreToolUse", "Read", ["file_path": "/a/b.txt"], at: 2)
        XCTAssertEqual(try row().accessibilityLabel(), "api. Reading b.txt · Working")

        module.setVisibility(panel: false, activeTab: "agents")
        let hidden = try row()
        count.stringValue = "untouched" // An update of the pill writes its text, also the same one.
        shell.segmentChanges = 0
        try apply("PreToolUse", "TodoWrite", plan("completed", "in_progress", "pending"), at: 3)
        XCTAssertEqual(module.board.sessions.first?.doing, ["Step 2 of 3", "Changing the file"])
        XCTAssertTrue(try row() === hidden, "The hidden tab is not rebuilt")
        XCTAssertEqual(count.stringValue, "untouched", "The pill is not updated")
        XCTAssertEqual(shell.segmentChanges, 0, "The notch is not measured")

        // The same three do change when there is something to show, so the checks above can fail.
        module.apply(AgentEvent(agent: "claude", event: "UserPromptSubmit", session: "other", cwd: "/code/web", at: 4))
        XCTAssertEqual(count.stringValue, "2 working")
        XCTAssertEqual(shell.segmentChanges, 1)
        module.setVisibility(panel: true, activeTab: "agents")
        XCTAssertFalse(try row() === hidden)
        XCTAssertEqual(try row().accessibilityLabel(), "api. Step 2 of 3 · Changing the file · Working")
        module.setVisibility(panel: false, activeTab: "agents")
    }
}
