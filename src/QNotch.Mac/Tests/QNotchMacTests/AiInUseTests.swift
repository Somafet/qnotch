import AppKit
import XCTest
@testable import QNotchMacCore
@testable import QNotchMac

/// Which usage provider is in use (spec/ai-usage.md, In use): the agent sessions decide it, without AppKit.
final class ProvidersInUseTests: XCTestCase {
    private var board = AgentBoard()
    private var clock = 0.0

    private func apply(_ agent: String, _ event: String, _ session: String, type: String? = nil) {
        clock += 1
        board.apply(AgentEvent(agent: agent, event: event, session: session, cwd: "/code/" + session, type: type, pid: agent == "claude" ? 41 : 42, at: clock))
    }

    func testAWorkingSessionLightsOnlyItsOwnProvider() {
        XCTAssertEqual(board.providersInUse, [])
        apply("claude", "UserPromptSubmit", "a")
        XCTAssertEqual(board.providersInUse, ["claude"])
        apply("claude", "SessionEnd", "a")
        apply("codex", "UserPromptSubmit", "b")
        XCTAssertEqual(board.providersInUse, ["codex"])
        apply("claude", "UserPromptSubmit", "c")
        XCTAssertEqual(board.providersInUse, ["claude", "codex"])
    }

    func testASessionThatDoesNotWorkLightsNothing() {
        for agent in ["claude", "codex"] {
            apply(agent, "SessionStart", agent + "-ready")
            apply(agent, "Notification", agent + "-asks", type: "permission_prompt")
            apply(agent, "Stop", agent + "-done")
        }
        XCTAssertEqual(Set(board.sessions.map(\.status)), [.ready, .needsYou, .done])
        XCTAssertEqual(board.sessions.count, 6)
        XCTAssertEqual(board.providersInUse, [])
    }

    func testTheProviderIsInUseUntilItsLastWorkingSessionStops() {
        apply("claude", "UserPromptSubmit", "a")
        apply("claude", "UserPromptSubmit", "b")
        apply("codex", "UserPromptSubmit", "c")
        apply("claude", "Stop", "a")
        XCTAssertEqual(board.providersInUse, ["claude", "codex"], "another Claude Code session still works")
        apply("claude", "Notification", "b", type: "permission_prompt")
        XCTAssertEqual(board.providersInUse, ["codex"], "it waits for an answer")
        apply("claude", "UserPromptSubmit", "b")
        XCTAssertEqual(board.providersInUse, ["claude", "codex"])
        board.processEnded(41) // the terminal closed
        XCTAssertEqual(board.providersInUse, ["codex"])
        apply("codex", "Stop", "c")
        XCTAssertEqual(board.providersInUse, [])
    }

    func testAT3CodeSessionCountsByTheAgentItRuns() throws {
        func session(_ provider: String, _ status: String, request: String = "") throws -> T3Session {
            try XCTUnwrap(T3Session.from(row: ["thread-" + provider, "native-" + provider, "run-1", provider, "Task", "/code/q", status, "2026-10-16T10:00:00.000Z", request], environment: ""))
        }
        _ = board.applyT3([try session("claudeAgent", "running")])
        XCTAssertEqual(board.providersInUse, ["claude"])
        _ = board.applyT3([try session("codex", "running")])
        XCTAssertEqual(board.providersInUse, ["codex"])
        _ = board.applyT3([try session("codex", "running", request: "user_input")])
        XCTAssertEqual(board.providersInUse, [], "it waits for the user")
        _ = board.applyT3([try session("opencode", "running")])
        XCTAssertEqual(board.sessions.map(\.status), [.working])
        XCTAssertEqual(board.providersInUse, [], "an agent without a usage provider")
    }
}

/// The dot on the Usage card and the provider cards.
final class InUseDotTests: XCTestCase {
    private var directory = FileManager.default.temporaryDirectory.appendingPathComponent("inuse-" + UUID().uuidString)
    private let registries = ModuleRegistries()
    private let agents = ProvidersInUse("agents")
    private var module: AiModule!
    private var windows: [NSWindow] = []
    private var diagnostics = false

    override func setUpWithError() throws {
        _ = NSApplication.shared
        diagnostics = Runtime.diagnostics
        Runtime.diagnostics = true // two providers with sample readings, two Claude accounts, and no requests
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        module = AiModule()
        module.initialize(ModuleContext(settings: SettingsStore(directory: directory), registries: registries, shell: nil))
        module.setVisibility(panel: true, activeTab: "home")
    }

    override func tearDown() {
        module.stop()
        module = nil
        windows = []
        Palette.style = nil
        Runtime.diagnostics = diagnostics
        try? FileManager.default.removeItem(at: directory)
    }

    /// The Agents feature registers what it knows while it is on, and the shell removes that with the module.
    private func turnAgentsOn() {
        registries.owner = "agents"
        registries.providersInUse.register(agents)
        registries.owner = nil
    }

    private func views(in view: NSView) -> [NSView] { [view] + view.subviews.flatMap(views) }

    /// The view as the module makes it, laid out in a window that never shows.
    private func show(_ registry: Registry<ViewContribution>, _ id: String, width: CGFloat, height: CGFloat) throws -> NSView {
        let view = try XCTUnwrap(registry.items.first { $0.id == id }).makeView()
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: width, height: height), styleMask: .borderless, backing: .buffered, defer: true)
        window.isReleasedWhenClosed = false
        view.frame = NSRect(x: 0, y: 0, width: width, height: height)
        window.contentView?.addSubview(view)
        windows.append(window)
        return view
    }
    private func card() throws -> NSView { try show(registries.cards, "ai.usage", width: 185, height: 111) }
    private func tab() throws -> NSView { try show(registries.tabs, "ai", width: 664, height: 308) }

    private func dots(_ view: NSView) -> [InUseDot] {
        view.layoutSubtreeIfNeeded()
        return views(in: view).compactMap { $0 as? InUseDot }.filter { !$0.isHiddenOrHasHiddenAncestor }
    }

    /// What stands before the dot in its row: a name, or the account picker.
    private func before(_ dot: InUseDot) throws -> NSView {
        let row = try XCTUnwrap(dot.superview as? NSStackView), index = try XCTUnwrap(row.arrangedSubviews.firstIndex(of: dot))
        return row.arrangedSubviews[index - 1]
    }
    private func text(_ view: NSView) -> String { (view as? NSTextField)?.stringValue ?? (view as? NSButton)?.attributedTitle.string ?? "" }

    func testTheDotFollowsTheProvidersNameInBothViews() throws {
        turnAgentsOn()
        let card = try card(), tab = try tab()
        XCTAssertTrue(dots(card).isEmpty && dots(tab).isEmpty, "nothing works yet")

        agents.set(["claude"])
        // With two accounts the Home row has the account picker where the name is; the provider card has the name as well.
        XCTAssertTrue(text(try before(XCTUnwrap(dots(card).first))).hasPrefix("Claude: "))
        XCTAssertEqual(try dots(tab).map { text(try before($0)) }, ["Claude Code"])
        XCTAssertEqual(dots(card).count, 1)

        agents.set(["codex"])
        for view in [card, tab] { XCTAssertEqual(try dots(view).map { text(try before($0)) }, ["Codex"]) }
        agents.set(["claude", "codex"])
        for view in [card, tab] { XCTAssertEqual(dots(view).count, 2) }
        agents.set([])
        for view in [card, tab] { XCTAssertTrue(dots(view).isEmpty) }
    }

    func testTheDotIsSmallStillNamedAndOnTheNamesLine() throws {
        turnAgentsOn()
        agents.set(["claude", "codex"])
        for view in [try card(), try tab()] {
            let shown = dots(view)
            XCTAssertEqual(shown.count, 2)
            for dot in shown {
                let name = try before(dot), row = try XCTUnwrap(dot.superview)
                let mark = try XCTUnwrap(dot.subviews.first as? FillView), drawn = mark.convert(mark.bounds, to: row)
                XCTAssertEqual(drawn.size, NSSize(width: 6, height: 6))
                XCTAssertEqual(mark.radius, 3)
                XCTAssertEqual(mark.fill, Palette.accent)
                // On the middle of the name's line, to the nearest pixel (spec/ui-conventions.md, Alignment).
                let line = name.alignmentRect(forFrame: name.frame)
                XCTAssertEqual(drawn.midY, line.midY, accuracy: 0.5, text(name))
                XCTAssertEqual(drawn.minX - line.maxX, 5, accuracy: 0.5, text(name))
                XCTAssertFalse(dot.frame.intersects(line), "the room for its tooltip takes clicks from \(text(name))")
                XCTAssertEqual(dot.toolTip, "In use")
                XCTAssertEqual(dot.accessibilityLabel(), "In use")
                XCTAssertEqual(dot.accessibilityIdentifier(), "ai-in-use")
                XCTAssertTrue(dot.isAccessibilityElement())
                mark.display()
                XCTAssertNil(mark.layer?.animationKeys(), "it moves")
            }
        }
    }

    /// Beside the name and the account picker: the dot is for the provider, so it stands between them.
    func testTheDotStandsBeforeTheAccountPickerOnTheProviderCard() throws {
        turnAgentsOn()
        agents.set(["claude"])
        let dot = try XCTUnwrap(dots(try tab()).first), row = try XCTUnwrap(dot.superview as? NSStackView)
        XCTAssertEqual(row.arrangedSubviews.prefix(3).map { $0 is InUseDot ? "dot" : text($0).prefix(11).trimmingCharacters(in: .whitespaces) }, ["Claude Code", "dot", "Default \u{FFFC}"])
        let picker = try XCTUnwrap(row.arrangedSubviews[2] as? NSButton)
        XCTAssertGreaterThanOrEqual(picker.frame.width, picker.intrinsicContentSize.width - 0.5, "the dot cuts the account's name")
    }

    func testNoRoomIsKeptWithoutTheDot() throws {
        let plain = try tab() // the Agents feature is off
        turnAgentsOn()
        let shown = try tab()
        func frames(_ view: NSView) -> [NSRect] {
            view.layoutSubtreeIfNeeded()
            return views(in: view).compactMap { $0 as? NSTextField }.map { $0.convert($0.bounds, to: view) }
        }
        let before = frames(plain)
        XCTAssertEqual(frames(shown), before)
        agents.set(["claude"])
        XCTAssertNotEqual(frames(shown), before)
        agents.set([])
        XCTAssertEqual(frames(shown), before)
    }

    /// It says the agent works, not what the usage is.
    func testTheDotShowsWithoutAReading() throws {
        turnAgentsOn()
        agents.set(["claude"])
        let work = try XCTUnwrap(module.accounts.last)
        let card = try card(), tab = try tab()
        module.claudeResults[work.path] = .unavailable("Not signed in.")
        module.showAccount(work)
        guard case .unavailable? = module.claude.result else { return XCTFail("the reading is not unavailable") }
        for view in [card, tab] { XCTAssertEqual(dots(view).count, 1, "unavailable") }
        module.showAccount(module.accounts[0])
        for view in [card, tab] { XCTAssertEqual(dots(view).count, 1, "another account of the same provider") }
        module.claudeResults[work.path] = nil
        module.showAccount(work)
        XCTAssertNil(module.claude.result)
        for view in [card, tab] { XCTAssertEqual(dots(view).count, 1, "checking") }
    }

    /// The feature can come after the usage views, go, and come back.
    func testTheDotGoesWithTheAgentsFeature() throws {
        let card = try card()
        XCTAssertTrue(dots(card).isEmpty)
        agents.set(["codex"])
        XCTAssertTrue(dots(card).isEmpty, "nobody registered it")
        turnAgentsOn()
        XCTAssertEqual(dots(card).count, 1)
        registries.removeAll(owner: "agents")
        XCTAssertTrue(dots(card).isEmpty)
        XCTAssertEqual(module.inUse, [])
        turnAgentsOn()
        XCTAssertEqual(dots(card).count, 1)
    }

    /// The views are rebuilt when a provider starts or stops being in use, and only while someone looks.
    func testOnlyARealChangeRedraws() throws {
        turnAgentsOn()
        let card = try card()
        agents.set(["claude"])
        let dot = try XCTUnwrap(dots(card).first)
        agents.set(["claude"])
        XCTAssertTrue(dots(card).first === dot, "nothing changed")
        module.setVisibility(panel: false, activeTab: "home")
        agents.set(["claude", "codex"])
        XCTAssertEqual(module.inUse, ["claude", "codex"])
        XCTAssertTrue(dots(card).count == 1 && dots(card).first === dot, "drawn while the panel is closed")
        module.setVisibility(panel: true, activeTab: "home")
        XCTAssertEqual(dots(card).count, 2, "not up to date when the panel opens")
    }

    /// The real features in the real shell: hook events light the dot, and turning Agents off takes it away.
    func testWithTheAgentsFeatureOnAndOff() throws {
        let store = SettingsStore(directory: directory)
        var settings = GeneralSettings()
        settings.disabledModules = ModuleList.all.map(\.id).filter { $0 != "ai" }
        XCTAssertTrue(store.save("general", settings))
        let shell = ShellController(store: store, renderOnly: true)
        defer { shell.stop() }
        let usage = try XCTUnwrap(shell.module(AiModule.self))
        XCTAssertNil(shell.module(AgentsModule.self))
        usage.refreshViews()
        XCTAssertEqual(usage.inUse, [], "Agents is off")

        shell.updateGeneral { $0.setEnabled("agents", true) }
        let agents = try XCTUnwrap(shell.module(AgentsModule.self))
        XCTAssertTrue(shell.module(AiModule.self) === usage, "the AI module kept running")
        func apply(_ agent: String, _ event: String, type: String? = nil) {
            agents.apply(AgentEvent(agent: agent, event: event, session: agent, cwd: "/code/api", type: type, at: Date().timeIntervalSince1970))
        }
        apply("claude", "UserPromptSubmit")
        XCTAssertEqual(usage.inUse, ["claude"])
        apply("codex", "UserPromptSubmit")
        XCTAssertEqual(usage.inUse, ["claude", "codex"])
        apply("claude", "Notification", type: "permission_prompt")
        XCTAssertEqual(usage.inUse, ["codex"])
        agents.dismiss(try XCTUnwrap(agents.board.sessions.first { $0.agent == "codex" }))
        XCTAssertEqual(usage.inUse, [])
        apply("claude", "PostToolUse")
        XCTAssertEqual(usage.inUse, ["claude"])

        shell.updateGeneral { $0.setEnabled("agents", false) }
        XCTAssertEqual(usage.inUse, [])
        shell.updateGeneral { $0.setEnabled("agents", true) }
        XCTAssertEqual(usage.inUse, [], "a new Agents feature has no sessions")
        shell.updateGeneral { $0.setEnabled("ai", false) } // the other one alone
        XCTAssertNil(shell.module(AiModule.self))
        try XCTUnwrap(shell.module(AgentsModule.self)).apply(AgentEvent(agent: "claude", event: "UserPromptSubmit", session: "late", cwd: "/code/api", at: Date().timeIntervalSince1970))
        shell.updateGeneral { $0.setEnabled("ai", true) }
        XCTAssertEqual(try XCTUnwrap(shell.module(AiModule.self)).inUse, ["claude"], "AI usage turned on while an agent works")
    }
}
