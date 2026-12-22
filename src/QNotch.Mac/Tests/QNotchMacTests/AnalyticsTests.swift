import AppKit
import XCTest
@testable import QNotchMacCore
@testable import QNotchMac

private final class AnalyticsURLProtocol: URLProtocol {
    static var received: ((URLRequest) -> Void)?
    static var status = 200
    override class func canInit(with request: URLRequest) -> Bool { true }
    override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }
    override func startLoading() {
        Self.received?(request)
        client?.urlProtocol(self, didReceive: HTTPURLResponse(url: request.url!, statusCode: Self.status, httpVersion: nil, headerFields: nil)!, cacheStoragePolicy: .notAllowed)
        client?.urlProtocolDidFinishLoading(self)
    }
    override func stopLoading() {}
}

final class AnalyticsTests: XCTestCase {
    @MainActor func testDeviceActionsAndSilentInboxes() async throws {
        _ = NSApplication.shared
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let registries = ModuleRegistries()
        let context = ModuleContext(settings: .init(directory: root), registries: registries, shell: nil)
        let tray = FileTrayModule(), clipboard = ClipboardModule()
        let previous = Runtime.diagnostics, previousClient = Analytics.client
        Runtime.diagnostics = true
        tray.initialize(context); clipboard.initialize(context); clipboard.stop()
        Runtime.diagnostics = false
        let discovery = DeviceDiscoveryTests.Fake()
        let module = DevicesModule(discovery: discovery, inbox: root)
        let peer = DevicePeer(id: UUID().uuidString.lowercased(), name: "Synthetic peer", host: "127.0.0.1", port: 43210)
        let config = URLSessionConfiguration.ephemeral
        config.protocolClasses = [AnalyticsURLProtocol.self]
        let sent = expectation(description: "Local command batch")
        var captured: [String: Any]?
        AnalyticsURLProtocol.status = 200
        AnalyticsURLProtocol.received = { captured = Self.body(of: $0); sent.fulfill() }
        let client = ProductAnalytics(configuration: .init(key: "synthetic"), enabled: true, version: "test", session: URLSession(configuration: config)) {
            AnalyticsIdentity(distinctID: String(repeating: "a", count: 64), installID: String(repeating: "b", count: 64), source: "anonymous")
        }
        Analytics.client = client
        let oldKeys = Keychain.inMemory
        Keychain.inMemory = [:]
        defer {
            module.stop(); tray.stop(); clipboard.stop()
            Analytics.client = previousClient; client.setEnabled(false); AnalyticsURLProtocol.received = nil
            Runtime.diagnostics = previous; Keychain.inMemory = oldKeys
            try? FileManager.default.removeItem(at: root)
        }

        let file = root.appendingPathComponent("private.bin")
        let inbox = try XCTUnwrap(registries.fileInboxes.items.first)
        let texts = try XCTUnwrap(registries.textInboxes.items.first)
        var forwarded = false
        registries.sharedText.items.first?.changed = { _ in forwarded = true }
        XCTAssertFalse(texts.receive("   ", peer.name))
        XCTAssertTrue(texts.receive("private text", peer.name))
        XCTAssertTrue(clipboard.history.entries.first?.meta.hasPrefix("From Synthetic peer") == true)
        XCTAssertFalse(forwarded)
        for index in 0..<FileTrayList.limit { inbox.receive(root.appendingPathComponent(String(index)), peer.name) }
        let before = tray.items
        XCTAssertEqual(before.count, FileTrayList.limit)
        XCTAssertEqual(before.first?.sender, peer.name)
        inbox.receive(file, peer.name)
        XCTAssertEqual(tray.items, before)
        XCTAssertEqual(client.bufferedCount, 0)

        var settings = DevicesSettings()
        settings.port = 0
        XCTAssertTrue(context.settings.save("devices", settings))
        module.initialize(context)
        module.add()
        for _ in 0..<100 where !module.active { try await Task.sleep(nanoseconds: 10_000_000) }
        XCTAssertTrue(discovery.running)
        module.done()
        XCTAssertFalse(module.active)
        XCTAssertEqual(client.bufferedCount, 1)
        module.stop()

        settings.peers = [peer]
        XCTAssertTrue(context.settings.save("devices", settings))
        let actions = DevicesModule(discovery: discovery, inbox: root)
        actions.initialize(context)
        defer { actions.stop() }
        actions.add()
        for _ in 0..<100 where !actions.active { try await Task.sleep(nanoseconds: 10_000_000) }
        let port = try XCTUnwrap(actions.node?.port)
        let beforePair = client.bufferedCount
        actions.pair(DeviceWire.address("mistyped"))
        XCTAssertEqual(client.bufferedCount, beforePair)
        let again = DevicePeer(id: peer.id, name: peer.name, host: peer.host, port: port)
        let nearby = DevicePeer(id: UUID().uuidString.lowercased(), name: peer.name, host: peer.host, port: port)
        let address = try XCTUnwrap(DeviceWire.address(peer.host + ":\(port)"))
        for target in [nearby, address, again] {
            actions.pair(target)
            let accepted = client.bufferedCount
            actions.pair(target)
            XCTAssertEqual(client.bufferedCount, accepted)
            for _ in 0..<100 where actions.connecting != nil { try await Task.sleep(nanoseconds: 10_000_000) }
            XCTAssertNil(actions.connecting)
        }
        actions.confirm(); actions.cancel()
        actions.sendFiles(peer, [file, file])
        actions.sendText(peer, "private text") { _ in }
        actions.cancelSend()
        actions.sharing(false)
        actions.change(peer, key: \.receive, to: true)
        actions.change(peer, key: \.syncNotes, to: false)
        actions.change(peer, key: \.syncClipboard, to: true)
        actions.remove(peer)
        client.flush()
        await fulfillment(of: [sent], timeout: 3)
        let events = try XCTUnwrap(captured?["batch"] as? [[String: Any]]).compactMap { $0["properties"] as? [String: Any] }
        let allowed: Set<String> = ["install_id", "identity_source", "schema_version", "platform", "app_version", "$process_person_profile",
                                    "module", "action", "surface", "outcome", "target", "enabled"]
        for event in events {
            XCTAssertTrue(Set(event.keys).isSubset(of: allowed))
            XCTAssertEqual(event["module"] as? String, "devices")
            XCTAssertEqual(event["surface"] as? String, "ui")
        }
        XCTAssertEqual(events.map { event in
            [event["action"] as? String ?? "-", event["target"] as? String ?? "-", (event["enabled"] as? Bool).map(String.init) ?? "-"]
        }, [["add", "-", "-"], ["add", "-", "-"], ["pair", "devices_nearby", "-"], ["pair", "devices_address", "-"], ["pair", "devices_again", "-"],
            ["confirm", "-", "-"], ["cancel_pair", "-", "-"], ["send_files", "-", "-"], ["send_text", "-", "-"], ["cancel_send", "-", "-"],
            ["change", "devices_sharing", "false"], ["change", "devices_receive", "true"], ["change", "devices_notes", "false"],
            ["change", "devices_clipboard", "true"], ["remove", "-", "-"]])
    }

    private var root: URL {
        URL(fileURLWithPath: #filePath).deletingLastPathComponent().deletingLastPathComponent()
            .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
    }
    private func fixture(_ name: String) throws -> [String: Any] {
        try XCTUnwrap(JSONSerialization.jsonObject(with: Data(contentsOf: root.appendingPathComponent("tests/fixtures/analytics/" + name))) as? [String: Any])
    }
    func testNativeCatalogIsSubsetOfSharedContract() throws {
        let catalog = try fixture("catalog-v1.json")
        let modules = try XCTUnwrap(catalog["modules"] as? [String: [String]])
        XCTAssertEqual(catalog["event"] as? String, "qnotch_action")
        XCTAssertEqual(Set(catalog["surfaces"] as? [String] ?? []), AnalyticsCatalog.surfaces)
        XCTAssertTrue(AnalyticsCatalog.targets.isSubset(of: Set(catalog["targets"] as? [String] ?? [])))
        for (module, actions) in AnalyticsCatalog.actions {
            XCTAssertTrue(actions.isSubset(of: Set(modules[module] ?? [])), module)
        }
        XCTAssertFalse(AnalyticsCatalog.accepts(module: "notes", action: "private note text", surface: "ui"))
        // Every module can be named: lifecycle modules and tab events drop an id the catalog lacks.
        let ids = ModuleList.all.map(\.id)
        XCTAssertEqual(AnalyticsCatalog.moduleTargets(ids).count, Set(ids).count, "a module is missing from the analytics catalog")
    }
    func testIdentityMatchesSharedSHA256Vectors() throws {
        let vectors = try XCTUnwrap(try fixture("identity-v1.json")["vectors"] as? [[String: String]])
        for vector in vectors { XCTAssertEqual(AnalyticsIdentity.hash(try XCTUnwrap(vector["raw"])), vector["sha256"]) }
    }
    func testConsentDefaultsAndLocalSetupIsolation() throws {
        let original = try JSONDecoder().decode(GeneralSettings.self, from: Data("{}".utf8))
        XCTAssertTrue(original.shareUsageData)
        var general = original; general.shareUsageData = false
        XCTAssertFalse(try JSONDecoder().decode(GeneralSettings.self, from: JSONEncoder().encode(general)).shareUsageData)
        func snapshot(_ general: GeneralSettings) -> SetupCode.Snapshot {
            SetupCode.Snapshot(general: general, gameMode: GameModeSettings(), timer: TimerSettings(), weather: WeatherSettings(), notifications: NotificationSettings(), ai: AiSettings(), agents: AgentsSettings())
        }
        let local = snapshot(general)
        let imported = try SetupCode.read(SetupCode.export(local), current: snapshot(original), modules: [])
        XCTAssertTrue(imported.result.general.shareUsageData, "Import retains receiver's local consent")
    }
    func testIdentityIsPersistentAndProviderPrecedenceIsHashed() throws {
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: directory) }
        try FileManager.default.createDirectory(at: directory.appendingPathComponent(".codex"), withIntermediateDirectories: true)
        let install = try XCTUnwrap(AnalyticsIdentity.resolve(directory: directory, environment: [:], home: directory))
        XCTAssertEqual(install.source, "anonymous")
        XCTAssertEqual(install.installID, AnalyticsIdentity.resolve(directory: directory, environment: [:], home: directory)?.installID)
        try Data(#"{"tokens":{"account_id":"synthetic-codex"}}"#.utf8).write(to: directory.appendingPathComponent(".codex/auth.json"))
        try Data(#"{"userID":"synthetic-claude"}"#.utf8).write(to: directory.appendingPathComponent(".claude.json"))
        let provider = try XCTUnwrap(AnalyticsIdentity.resolve(directory: directory, environment: [:], home: directory))
        XCTAssertEqual(provider.source, "codex")
        XCTAssertEqual(provider.distinctID, AnalyticsIdentity.hash("synthetic-codex"))
        XCTAssertEqual(provider.installID, install.installID)
    }
    func testDisabledAndUnconfiguredNeverResolveIdentity() {
        let network = expectation(description: "no network"); network.isInverted = true
        AnalyticsURLProtocol.received = { _ in network.fulfill() }
        defer { AnalyticsURLProtocol.received = nil }
        let transport = URLSessionConfiguration.ephemeral; transport.protocolClasses = [AnalyticsURLProtocol.self]
        var clients: [ProductAnalytics] = []
        var resolutions = 0
        for (key, enabled) in [("", true), ("synthetic", false)] {
            let client = ProductAnalytics(configuration: .init(key: key), enabled: enabled, version: "test", session: URLSession(configuration: transport)) { resolutions += 1; return nil }
            clients.append(client)
            client.capture(module: "shell", action: "open_panel"); client.flush()
            XCTAssertEqual(client.bufferedCount, 0)
        }
        XCTAssertEqual(resolutions, 0)
        wait(for: [network], timeout: 0.1)
        withExtendedLifetime(clients) {}
    }
    private static func body(of request: URLRequest) -> [String: Any]? {
        // URLProtocol may expose the body as a stream.
        var data = request.httpBody ?? Data()
        if let stream = request.httpBodyStream {
            stream.open(); defer { stream.close() }
            var buffer = [UInt8](repeating: 0, count: 4096)
            while stream.hasBytesAvailable {
                let count = stream.read(&buffer, maxLength: buffer.count)
                if count <= 0 { break }; data.append(contentsOf: buffer.prefix(count))
            }
        }
        return (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
    }
    /// spec/panel-tabs.md: a swipe records the tab it selects; one past an end, or ignored, records nothing.
    @MainActor
    func testASwipeRecordsItsTabWithTheGestureSurface() throws {
        _ = NSApplication.shared
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let store = SettingsStore(directory: directory)
        var settings = GeneralSettings()
        settings.disabledModules = ModuleList.all.map(\.id)
        settings.reduceMotion = true
        XCTAssertTrue(store.save("general", settings))
        let shell = ShellController(store: store, renderOnly: true)
        defer { shell.stop(); try? FileManager.default.removeItem(at: directory) }
        // Real tab ids, so the catalog knows them as targets.
        for (order, id) in ["media", "timer", "clipboard"].enumerated() {
            shell.registries.tabs.register(ViewContribution(id: id, title: id, order: order) { NSView() })
        }
        shell.updateGeneral { $0.setTabVisible("timer", false) }
        shell.scrolling.buttonHeld = { false }

        let sent = expectation(description: "batch")
        let config = URLSessionConfiguration.ephemeral; config.protocolClasses = [AnalyticsURLProtocol.self]
        var captured: [String: Any]?
        AnalyticsURLProtocol.status = 200
        AnalyticsURLProtocol.received = { captured = Self.body(of: $0); sent.fulfill() }
        let client = ProductAnalytics(configuration: .init(key: "synthetic"), enabled: true, version: "test", session: URLSession(configuration: config)) {
            AnalyticsIdentity(distinctID: String(repeating: "a", count: 64), installID: String(repeating: "b", count: 64), source: "anonymous")
        }
        shell.open(keyboard: false, recordAction: false)
        let previousClient = Analytics.client
        Analytics.client = client
        defer { Analytics.client = previousClient; AnalyticsURLProtocol.received = nil }
        func swipe(_ step: TabSwipe.Step, follows: Bool = true) throws -> String {
            shell.scrolling.followsPages = { follows }
            let frame = try XCTUnwrap(shell.expectedFrame)
            let point = shell.panel.convertPoint(fromScreen: NSPoint(x: frame.midX, y: frame.midY))
            ScrollEvents.swipe(step, at: point).forEach(shell.panel.sendEvent)
            return shell.activeTab
        }
        XCTAssertEqual(try swipe(.previous), "home", "past the first tab")
        XCTAssertEqual(try swipe(.next, follows: false), "home", "ignored")
        XCTAssertEqual(try swipe(.next), "media")
        XCTAssertEqual(try swipe(.next), "clipboard", "a hidden tab is skipped")
        XCTAssertEqual(try swipe(.next), "clipboard", "past the last tab")
        Analytics.record("shell", "toggle_pin")
        client.flush()
        wait(for: [sent], timeout: 2)
        let events = try XCTUnwrap(captured?["batch"] as? [[String: Any]]).compactMap { $0["properties"] as? [String: Any] }
        XCTAssertEqual(events.map { [$0["action"], $0["target"], $0["surface"]].map { $0 as? String ?? "-" } },
                       [["select_tab", "media", "gesture"], ["select_tab", "clipboard", "gesture"], ["toggle_pin", "-", "ui"]])
        client.setEnabled(false)
    }
    /// spec/themes.md, Privacy: a change of the selection, an import with the kind of file before its change, and nothing about the style or about
    /// what did not change it.
    @MainActor
    func testAStyleRecordsOnlyThatItChanged() throws {
        _ = NSApplication.shared
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let store = SettingsStore(directory: directory)
        var settings = GeneralSettings()
        settings.disabledModules = ModuleList.all.map(\.id)
        settings.reduceMotion = true
        XCTAssertTrue(store.save("general", settings))
        let shell = ShellController(store: store, renderOnly: true)
        let page = SettingsController(shell: shell, selected: "appearance")
        defer { shell.stop(); Palette.style = nil; try? FileManager.default.removeItem(at: directory) }

        let sent = expectation(description: "batch")
        let config = URLSessionConfiguration.ephemeral; config.protocolClasses = [AnalyticsURLProtocol.self]
        var captured: [String: Any]?
        AnalyticsURLProtocol.status = 200
        AnalyticsURLProtocol.received = { captured = Self.body(of: $0); sent.fulfill() }
        let client = ProductAnalytics(configuration: .init(key: "synthetic"), enabled: true, version: "test", session: URLSession(configuration: config)) {
            AnalyticsIdentity(distinctID: String(repeating: "a", count: 64), installID: String(repeating: "b", count: 64), source: "anonymous")
        }
        let previousClient = Analytics.client
        Analytics.client = client
        defer { Analytics.client = previousClient; AnalyticsURLProtocol.received = nil }
        let themes = root.appendingPathComponent("tests/fixtures/themes")
        shell.chooseStyle("default")
        page.importTheme(from: nil)
        page.importTheme(from: themes.appendingPathComponent("invalid/empty.qnotchtheme"))
        shell.chooseStyle("midnight") // 1
        shell.chooseStyle("midnight")
        page.exportTheme(to: directory.appendingPathComponent("export.qnotchtheme"))
        page.importTheme(from: themes.appendingPathComponent("valid/plain.qnotchtheme")) // 2
        page.importTheme(from: themes.appendingPathComponent("valid/darkest.qnotchtheme")) // 3: over a selected Custom
        page.importTheme(from: themes.appendingPathComponent("packs/invalid/nine.qnotchpack"))
        page.importTheme(from: themes.appendingPathComponent("packs/valid/eight.qnotchpack")) // 4: a collection
        page.importTheme(from: themes.appendingPathComponent("packs/valid/one.qnotchpack")) // 5: over a selected collection theme
        shell.chooseStyle("frost") // 6
        client.flush()
        wait(for: [sent], timeout: 2)
        let events = try XCTUnwrap(captured?["batch"] as? [[String: Any]]).compactMap { $0["properties"] as? [String: Any] }
        let change = ["settings", "change", "style"], file = ["settings", "import_style", "theme_file"], collection = ["settings", "import_style", "theme_collection"]
        XCTAssertEqual(events.map { [$0["module"], $0["action"], $0["target"]].map { $0 as? String ?? "-" } },
                       [change, file, change, file, change, collection, change, collection, change, change])
        XCTAssertTrue(events.allSatisfy { $0["enabled"] == nil })
        client.setEnabled(false)
    }
    /// spec/analytics.md: an accent swatch records a change of the color; clicking the selected one records nothing.
    @MainActor
    func testAnAccentRecordsOnlyThatItChanged() throws {
        _ = NSApplication.shared
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let store = SettingsStore(directory: directory)
        var settings = GeneralSettings()
        settings.disabledModules = ModuleList.all.map(\.id)
        settings.reduceMotion = true
        settings.accent = GeneralSettings.accents[0]
        XCTAssertTrue(store.save("general", settings))
        let shell = ShellController(store: store, renderOnly: true)
        let page = SettingsController(shell: shell, selected: "appearance")
        page.select("appearance", animated: false)
        defer { shell.stop(); Palette.style = nil; Palette.accentOverride = nil; try? FileManager.default.removeItem(at: directory) }

        let sent = expectation(description: "batch")
        let config = URLSessionConfiguration.ephemeral; config.protocolClasses = [AnalyticsURLProtocol.self]
        var captured: [String: Any]?
        AnalyticsURLProtocol.status = 200
        AnalyticsURLProtocol.received = { captured = Self.body(of: $0); sent.fulfill() }
        let client = ProductAnalytics(configuration: .init(key: "synthetic"), enabled: true, version: "test", session: URLSession(configuration: config)) {
            AnalyticsIdentity(distinctID: String(repeating: "a", count: 64), installID: String(repeating: "b", count: 64), source: "anonymous")
        }
        let previousClient = Analytics.client
        Analytics.client = client
        defer { Analytics.client = previousClient; AnalyticsURLProtocol.received = nil }

        // The swatches as the page shows them now: a change rebuilds the page, so look them up for every click.
        func swatch(_ value: String?) throws -> NSButton {
            func views(in view: NSView) -> [NSView] { [view] + view.subviews.flatMap(views) }
            let group = try XCTUnwrap(views(in: try XCTUnwrap(page.window.contentView)).first {
                $0.accessibilityRole() == .radioGroup && $0.accessibilityLabel() == L.t("settings.appearance.accent-color")
            } as? NSStackView, "the accent swatches")
            let label = value ?? L.t("settings.appearance.automatic")
            return try XCTUnwrap(group.arrangedSubviews.compactMap { $0 as? NSButton }.first { $0.accessibilityLabel() == label }, label)
        }
        func click(_ value: String?, expect accent: String?, recorded: Int, _ what: String) throws {
            let button = try swatch(value)
            let selected = value == shell.general.accent
            button.performClick(nil)
            XCTAssertEqual(shell.general.accent, accent, what)
            XCTAssertEqual(store.load("general", default: GeneralSettings()).accent, accent, what)
            XCTAssertEqual(client.bufferedCount, recorded, what)
            XCTAssertEqual(try swatch(accent).accessibilityValue() as? NSNumber, 1, what)
            if selected { XCTAssertTrue(try swatch(value) === button, "\(what): the page is not rebuilt") }
        }
        let other = GeneralSettings.accents[1]
        try click(GeneralSettings.accents[0], expect: GeneralSettings.accents[0], recorded: 0, "the selected color")
        try click(other, expect: other, recorded: 1, "another color")
        try click(other, expect: other, recorded: 1, "that color again")
        try click(nil, expect: nil, recorded: 2, "multicolor")
        try click(nil, expect: nil, recorded: 2, "multicolor again")
        client.flush()
        wait(for: [sent], timeout: 2)
        let events = try XCTUnwrap(captured?["batch"] as? [[String: Any]]).compactMap { $0["properties"] as? [String: Any] }
        XCTAssertEqual(events.map { [$0["module"], $0["action"], $0["target"]].map { $0 as? String ?? "-" } },
                       Array(repeating: ["settings", "change", "accent"], count: 2))
        XCTAssertTrue(events.allSatisfy { $0["enabled"] == nil })
        client.setEnabled(false)
    }
    func testPayloadHasOnlyApprovedPropertiesAndOptOutDropsQueue() throws {
        let sent = expectation(description: "batch")
        let config = URLSessionConfiguration.ephemeral; config.protocolClasses = [AnalyticsURLProtocol.self]
        let session = URLSession(configuration: config)
        var captured: [String: Any]?
        AnalyticsURLProtocol.status = 200
        AnalyticsURLProtocol.received = { request in
            captured = Self.body(of: request)
            sent.fulfill()
        }
        defer { AnalyticsURLProtocol.received = nil }
        let client = ProductAnalytics(configuration: .init(key: "synthetic"), enabled: true, version: "test", session: session) {
            AnalyticsIdentity(distinctID: String(repeating: "a", count: 64), installID: String(repeating: "b", count: 64), source: "anonymous")
        }
        client.capture(module: "shell", action: "select_tab", surface: "hotkey", target: "notes", enabled: true)
        client.flush()
        wait(for: [sent], timeout: 2)
        let events = try XCTUnwrap(captured?["batch"] as? [[String: Any]])
        let properties = try XCTUnwrap(events.first?["properties"] as? [String: Any])
        XCTAssertEqual(Set(properties.keys), ["install_id", "identity_source", "schema_version", "platform", "app_version", "module", "action", "surface", "outcome", "$process_person_profile", "target", "enabled"])
        XCTAssertEqual(properties["$process_person_profile"] as? Bool, false)
        XCTAssertEqual(properties["outcome"] as? String, "requested")
        XCTAssertEqual(properties["platform"] as? String, "macos")
        XCTAssertEqual(properties["target"] as? String, "notes")
        XCTAssertEqual(properties["enabled"] as? Bool, true)
        XCTAssertEqual(events.first?["distinct_id"] as? String, String(repeating: "a", count: 64))
        client.capture(module: "notes", action: "save")
        client.setEnabled(false)
        XCTAssertEqual(client.bufferedCount, 0)
        client.capture(module: "shell", action: "quit")
        XCTAssertEqual(client.bufferedCount, 0)
    }
    func testUnknownTargetsAndDiagnosticActionsCannotResolveIdentity() {
        var resolutions = 0
        let client = ProductAnalytics(configuration: .init(key: "synthetic"), enabled: true, version: "test") { resolutions += 1; return nil }
        client.capture(module: "shell", action: "select_tab", target: "private window title")
        XCTAssertEqual(client.bufferedCount, 0)
        let previous = Runtime.diagnostics, previousClient = Analytics.client
        defer { Runtime.diagnostics = previous; Analytics.client = previousClient }
        Analytics.client = client; Runtime.diagnostics = true
        Analytics.record("shell", "open_panel")
        XCTAssertEqual(client.bufferedCount, 0)
        XCTAssertEqual(resolutions, 0)
    }
    func testIdentityStagingIsBoundedAndOptOutInvalidatesResolution() {
        let began = expectation(description: "identity began")
        let release = DispatchSemaphore(value: 0)
        let client = ProductAnalytics(configuration: .init(key: "synthetic"), enabled: true, version: "test") {
            began.fulfill(); _ = release.wait(timeout: .now() + 5)
            return AnalyticsIdentity(distinctID: "synthetic", installID: "synthetic", source: "anonymous")
        }
        for _ in 0..<1005 { client.capture(module: "notes", action: "save") }
        wait(for: [began], timeout: 2)
        XCTAssertEqual(client.bufferedCount, 1000)
        client.setEnabled(false)
        release.signal()
        XCTAssertEqual(client.bufferedCount, 0)
        client.capture(module: "shell", action: "quit")
        XCTAssertEqual(client.bufferedCount, 0)
    }

    func testTransient408RetriesWithStableEventUUID() {
        let retried = expectation(description: "retry")
        retried.expectedFulfillmentCount = 2
        let config = URLSessionConfiguration.ephemeral; config.protocolClasses = [AnalyticsURLProtocol.self]
        var ids: [String] = []
        AnalyticsURLProtocol.received = { request in
            var data = request.httpBody ?? Data()
            if let stream = request.httpBodyStream {
                stream.open(); defer { stream.close() }
                var buffer = [UInt8](repeating: 0, count: 4096)
                while stream.hasBytesAvailable {
                    let count = stream.read(&buffer, maxLength: buffer.count)
                    if count <= 0 { break }; data.append(contentsOf: buffer.prefix(count))
                }
            }
            let root = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
            let event = (root?["batch"] as? [[String: Any]])?.first
            ids.append(event?["uuid"] as? String ?? "missing")
            AnalyticsURLProtocol.status = ids.count == 1 ? 408 : 200
            retried.fulfill()
        }
        defer { AnalyticsURLProtocol.received = nil }
        let client = ProductAnalytics(configuration: .init(key: "synthetic"), enabled: true, version: "test", session: URLSession(configuration: config)) {
            AnalyticsIdentity(distinctID: String(repeating: "a", count: 64), installID: String(repeating: "b", count: 64), source: "anonymous")
        }
        client.capture(module: "notes", action: "save"); client.flush()
        wait(for: [retried], timeout: 5)
        client.setEnabled(false)
        XCTAssertEqual(ids.count, 2)
        XCTAssertNotEqual(ids.first, "missing")
        XCTAssertEqual(ids.first, ids.last)
    }

    func testLifecycleMatchesSharedContractAndCarriesOnlyFixedValues() throws {
        let lifecycle = try XCTUnwrap(try fixture("catalog-v1.json")["lifecycle"] as? [String: Any])
        XCTAssertEqual(lifecycle["event"] as? String, "qnotch_active")
        XCTAssertEqual(Set(lifecycle["reasons"] as? [String] ?? []), AnalyticsCatalog.lifecycleReasons)
        XCTAssertEqual(Set(lifecycle["previous_exit"] as? [String] ?? []), AnalyticsCatalog.previousExits)
        XCTAssertEqual(Set((lifecycle["channels"] as? [String: [String]])?["macos"] ?? []), AnalyticsCatalog.channels)
        XCTAssertEqual(Set(lifecycle["styles"] as? [String] ?? []), AnalyticsCatalog.styles)
        // A collection never says which of its themes shows, and a style without a fixed value is not sent.
        for id in NotchTheme.collectionStyles { XCTAssertEqual(AnalyticsCatalog.style(id), "collection") }
        for id in [NotchTheme.defaultStyle, LiquidGlass.style, NotchTheme.customStyle] + NotchTheme.builtInStyles { XCTAssertEqual(AnalyticsCatalog.style(id), id) }
        XCTAssertNil(AnalyticsCatalog.style("My own theme")); XCTAssertNil(AnalyticsCatalog.style("pack-9"))
        XCTAssertEqual(AnalyticsCatalog.moduleTargets(["timer", "stats", "note", "private window title", "stats"]), ["notes", "pomodoro", "stats"])

        let sent = expectation(description: "lifecycle batch")
        let config = URLSessionConfiguration.ephemeral; config.protocolClasses = [AnalyticsURLProtocol.self]
        var captured: [String: Any]?
        AnalyticsURLProtocol.status = 200
        AnalyticsURLProtocol.received = { request in
            var data = request.httpBody ?? Data()
            if let stream = request.httpBodyStream {
                stream.open(); defer { stream.close() }
                var buffer = [UInt8](repeating: 0, count: 4096)
                while stream.hasBytesAvailable {
                    let count = stream.read(&buffer, maxLength: buffer.count)
                    if count <= 0 { break }; data.append(contentsOf: buffer.prefix(count))
                }
            }
            captured = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
            sent.fulfill()
        }
        defer { AnalyticsURLProtocol.received = nil }
        let client = ProductAnalytics(configuration: .init(key: "synthetic"), enabled: true, version: "test", session: URLSession(configuration: config)) {
            AnalyticsIdentity(distinctID: String(repeating: "a", count: 64), installID: String(repeating: "b", count: 64), source: "anonymous")
        }
        client.lifecycle(reason: "launch", channel: "direct", modules: ["timer", "stats"], style: "pack-3", previousExit: "unclean")
        client.lifecycle(reason: "launch", channel: "unlisted channel", modules: [], style: "default")
        client.lifecycle(reason: "reboot", channel: "direct", modules: [], style: "default")
        client.lifecycle(reason: "day", channel: "direct", modules: [], style: "default", previousExit: "crashed")
        XCTAssertEqual(client.bufferedCount, 1)
        client.flush()
        wait(for: [sent], timeout: 2)
        let event = try XCTUnwrap((captured?["batch"] as? [[String: Any]])?.first)
        XCTAssertEqual(event["event"] as? String, "qnotch_active")
        let properties = try XCTUnwrap(event["properties"] as? [String: Any])
        XCTAssertEqual(Set(properties.keys), ["install_id", "identity_source", "schema_version", "platform", "app_version", "$process_person_profile", "reason", "channel", "modules", "style", "previous_exit"])
        XCTAssertEqual(properties["reason"] as? String, "launch")
        XCTAssertEqual(properties["channel"] as? String, "direct")
        XCTAssertEqual(properties["modules"] as? [String], ["pomodoro", "stats"])
        XCTAssertEqual(properties["style"] as? String, "collection")
        XCTAssertEqual(properties["previous_exit"] as? String, "unclean")
        XCTAssertEqual(properties["$process_person_profile"] as? Bool, false)
        client.setEnabled(false)
        client.lifecycle(reason: "day", channel: "direct", modules: [], style: "default")
        XCTAssertEqual(client.bufferedCount, 0)
    }

    /// A drag or a run of arrow keys on a settings slider records one action; saving does not change.
    func testSettingsSlidersRecordOncePerGesture() {
        _ = NSApplication.shared
        let client = ProductAnalytics(configuration: .init(key: "synthetic"), enabled: true, version: "test") { nil }
        let previous = Analytics.client
        defer { Analytics.client = previous; client.setEnabled(false) }
        Analytics.client = client

        var saved: [Int] = []
        let hover = SettingsSlider("Hover delay", target: "hover_delay", value: 100, range: 0...600, step: 10) { saved.append($0) }
        hover.follow(dragging: false) // a click that changes nothing
        XCTAssertEqual(client.bufferedCount, 0)
        saved = []
        for value in stride(from: 101, through: 300, by: 1) { hover.slider.doubleValue = Double(value); hover.follow(dragging: true) }
        XCTAssertEqual(saved, [])
        hover.follow(dragging: false)
        XCTAssertEqual(saved, [300])
        XCTAssertEqual(client.bufferedCount, 1)

        // Another setting right after it is its own action. Arrow keys save every step.
        saved = []
        let close = SettingsSlider("Close delay", target: "close_delay", value: 100, range: 0...1500, step: 50) { saved.append($0) }
        for value in stride(from: 150, through: 500, by: 50) { close.slider.doubleValue = Double(value); close.follow(dragging: false) }
        XCTAssertEqual(saved, Array(stride(from: 150, through: 500, by: 50)))
        XCTAssertEqual(client.bufferedCount, 2)

        saved = []
        let opacity = SettingsController.opacitySlider(70) { saved.append($0) }
        for value in 71...80 { opacity.doubleValue = Double(value); opacity.sendAction(opacity.action, to: opacity.target) }
        XCTAssertEqual(saved, Array(71...80))
        XCTAssertEqual(client.bufferedCount, 3)
    }

    func testGesturesCoalesceAndRunStateReportsPreviousExit() throws {
        var gestures = AnalyticsGestures()
        XCTAssertTrue(gestures.starts("volume/set_volume", at: 10))
        XCTAssertFalse(gestures.starts("volume/set_volume", at: 11))
        XCTAssertFalse(gestures.starts("volume/set_volume", at: 12.4))
        XCTAssertTrue(gestures.starts("volume/set_volume", at: 13.9))
        XCTAssertTrue(gestures.starts("media/seek", at: 13.9))

        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: directory) }
        let file = directory.appendingPathComponent("analytics-run-state")
        XCTAssertEqual(AnalyticsRunState.previousExit(at: file), "none")
        XCTAssertTrue(AnalyticsRunState.mark(file, "running"))
        XCTAssertEqual(AnalyticsRunState.previousExit(at: file), "unclean")
        XCTAssertTrue(AnalyticsRunState.mark(file, "exited"))
        XCTAssertEqual(AnalyticsRunState.previousExit(at: file), "clean")
    }

}
