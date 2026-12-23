import AppKit
import XCTest
@testable import QNotchMacCore
@testable import QNotchMac

/// The header of the open panel: the name and the date, the tab strip and the buttons (spec/panel-tabs.md, Room in the header).
final class PanelHeaderTests: XCTestCase {
    private let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().deletingLastPathComponent()
        .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
    private var directory = FileManager.default.temporaryDirectory

    override func setUpWithError() throws {
        _ = NSApplication.shared
        directory = FileManager.default.temporaryDirectory.appendingPathComponent("qnotch-header-" + UUID().uuidString)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        DisplayOptions.increaseContrastOverride = false
    }

    override func tearDown() {
        Palette.style = nil
        Motion.userReduced = false
        DisplayOptions.increaseContrastOverride = nil
        L.start(saved: nil, forced: "en")
        try? FileManager.default.removeItem(at: directory)
    }

    private func views(in view: NSView?) -> [NSView] { view.map { [$0] + $0.subviews.flatMap { views(in: $0) } } ?? [] }

    /// Default, a color style, a glass style, and picture themes without frames, with the wider rounded text, and with frames.
    private func looks() throws -> [(name: String, style: NotchTheme?)] {
        func pictures(_ file: String, _ index: Int) throws -> NotchTheme {
            let theme = try ThemeCollection(contentsOf: root.appendingPathComponent("tests/fixtures/themes/pictures/valid/\(file).qnotchpack")).themes[index]
            XCTAssertTrue(theme.pictures?.prepare() ?? false)
            return theme
        }
        return [("Default", nil), ("a color style", try XCTUnwrap(NotchTheme.builtIn["midnight"])), ("a glass style", try XCTUnwrap(NotchTheme.builtIn["frost"])),
                ("without frames", try pictures("colors-only", 0)), ("rounded", try pictures("mixed-entries", 2)), ("framed", try pictures("limits", 0))]
    }

    /// The panel as wide as it opens. It shows `date` in place of today, so nothing here changes from day to day.
    private func panel(_ style: NotchTheme?, tabs count: Int, selected: String = "home", name: String = "Al", date: String = "Wed, Nov 25",
                       select: @escaping (String) -> Void = { _ in }, reorder: @escaping ([String]) -> Void = { _ in }) -> (view: PanelView, window: NSWindow) {
        Palette.style = style
        let tabs = ["home", "search"] + (2..<max(2, count)).map { "tab-\($0)" }
        let view = PanelView(tabs: tabs.prefix(count).map { PanelView.Tab(id: $0, symbol: "star", title: $0) }, selected: selected, profile: (name, nil), pinned: false,
                             select: select, togglePin: {}, openSettings: {}, toggleEdit: {}, reorderTabs: reorder)
        texts(view).date.stringValue = date
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 688, height: 330), styleMask: .borderless, backing: .buffered, defer: true)
        window.isReleasedWhenClosed = false
        view.frame = NSRect(x: 0, y: 0, width: 688, height: 330)
        window.contentView?.addSubview(view)
        window.contentView?.layoutSubtreeIfNeeded()
        return (view, window)
    }
    private func texts(_ view: PanelView) -> (name: NSTextField, date: NSTextField) {
        let texts = views(in: view.header[0]).compactMap { $0 as? NSTextField }.suffix(2)
        return (texts.first!, texts.last!)
    }
    /// The tabs from left to right.
    private func tabs(_ view: PanelView) -> [HoverButton] { view.tabBar.subviews.compactMap { $0 as? HoverButton }.sorted { $0.frame.minX < $1.frame.minX } }
    private func indicator(_ view: PanelView) throws -> NSView { try XCTUnwrap(view.tabBar.subviews.first { !($0 is HoverButton) }) }

    /// What holds for every header, whatever is in it.
    private func check(_ view: PanelView, _ what: String, line: UInt = #line) throws {
        let strip = view.tabBar.frame, tabs = tabs(view)
        let buttons = try ["panel-edit", "panel-pin", "open-settings"].map { id in try XCTUnwrap(views(in: view).first { $0.identifier?.rawValue == id }) }
            .map { view.convert($0.bounds, from: $0) }
        XCTAssertEqual(strip.midX, view.bounds.midX, accuracy: 0.5, "\(what): the strip is off center", line: line)
        if view.tabBar.editing || view.tabBar.selected == 0 {
            XCTAssertGreaterThanOrEqual(buttons[0].minX - strip.maxX, buttons[1].minX - buttons[0].maxX, "\(what): the strip touches the edit button", line: line)
        }
        let width = tabs.first?.frame.width ?? 0
        XCTAssertGreaterThanOrEqual(width, 28, "\(what): the tabs are too narrow for their icons", line: line)
        XCTAssertLessThanOrEqual(width, 40, what, line: line)
        for (place, tab) in tabs.enumerated() {
            XCTAssertEqual(tab.frame, NSRect(x: 3 + CGFloat(place) * (width + 2), y: 3, width: width, height: 28), "\(what): tab \(place) is out of line", line: line)
        }
        XCTAssertEqual(tabs.last?.frame.maxX ?? 0, view.tabBar.bounds.width - 3, "\(what): the tabs do not fill the strip", line: line)
        XCTAssertEqual(try indicator(view).frame, tabs.first { $0.isSelectedLook }?.frame, "\(what): the indicator is not on the selected tab", line: line)
        // Where the text itself stands: a label's frame is a little wider.
        let (name, date) = texts(view), places = [name, date].map { view.convert($0.alignmentRect(forFrame: $0.bounds), from: $0) }
        XCTAssertGreaterThanOrEqual(places[1].width, date.intrinsicContentSize.width, "\(what): the date is cut", line: line)
        XCTAssertLessThanOrEqual(places[1].maxX, strip.minX - 8, "\(what): the date runs into the strip", line: line)
        XCTAssertLessThanOrEqual(places[0].maxX, strip.minX - 8, "\(what): the name runs into the strip", line: line)
        XCTAssertEqual(name.lineBreakMode, .byTruncatingTail, line: line)
    }

    func testTheTabStripKeepsItsDistanceFromTheEditButton() throws {
        for (look, style) in try looks() {
            for count in [1, 2, 5, 10, 11, 12, 13] {
                var strips: [NSRect] = []
                for name in ["Al", "Alexandra", "Alexandra Konstantina of Somewhere"] {
                    let what = "\(look), \(count) tabs, a name of \(name.count)"
                    let (home, window) = panel(style, tabs: count, name: name)
                    defer { window.close() }
                    try check(home, what)
                    strips.append(home.tabBar.frame)
                    if count <= 10 { XCTAssertEqual(tabs(home)[0].frame.width, 40, "\(what): narrower with room to spare") }
                    home.setEditing(true, onHome: true)
                    home.layoutSubtreeIfNeeded()
                    try check(home, what + ", editing")
                    strips.append(home.tabBar.frame)
                    guard count > 1 else { continue }
                    // The edit button is hidden here, and comes back while editing.
                    let (other, second) = panel(style, tabs: count, selected: "search", name: name)
                    defer { second.close() }
                    try check(other, what + ", another tab")
                    strips.append(other.tabBar.frame)
                    other.setEditing(true, onHome: false)
                    other.layoutSubtreeIfNeeded()
                    try check(other, what + ", editing on another tab")
                    strips.append(other.tabBar.frame)
                }
                XCTAssertEqual(Set(strips.map(NSStringFromRect)).count, 1, "\(look), \(count) tabs: the strip moves with the name, the tab or edit mode: \(strips)")
            }
        }
    }

    /// Frames make the edges visible: with them, the strip and the three buttons are drawn apart.
    func testAFramedTabStripIsDrawnApartFromTheEditButton() throws {
        let framed = try XCTUnwrap(looks().last?.style)
        for count in [5, 11, 13] {
            let (view, window) = panel(framed, tabs: count)
            defer { window.close() }
            // The columns of the header with something drawn, from the strip on.
            let image = try ShellController.image(of: view), scale = CGFloat(image.width) / view.bounds.width
            let bitmap = NSBitmapImageRep(cgImage: image), row = Int((view.isFlipped ? view.tabBar.frame.midY : view.bounds.maxY - view.tabBar.frame.midY) * scale) + 1
            var runs: [ClosedRange<CGFloat>] = []
            for x in Int(view.tabBar.frame.minX * scale)..<image.width where (bitmap.colorAt(x: x, y: row)?.alphaComponent ?? 0) > 0.02 {
                let at = CGFloat(x) / scale
                if let last = runs.last, at - last.upperBound <= 1 / scale + 0.001 { runs[runs.count - 1] = last.lowerBound...at } else { runs.append(at...at) }
            }
            XCTAssertEqual(runs.count, 4, "\(count) tabs: the strip, edit, pin and settings do not stand apart: \(runs)")
            guard runs.count == 4 else { continue }
            let gaps = zip(runs, runs.dropFirst()).map { $1.lowerBound - $0.upperBound }
            XCTAssertGreaterThanOrEqual(gaps[0], max(gaps[1], gaps[2]), "\(count) tabs: \(gaps)")
        }
    }

    /// The longest date of the year, in every language the app has and in two with longer dates that it has no texts for yet.
    func testTheLongestDateOfALanguageIsWhole() throws {
        let locales = directory.appendingPathComponent("locales")
        try FileManager.default.copyItem(at: root.appendingPathComponent("locales"), to: locales)
        for code in ["hu", "de"] {
            let file = locales.appendingPathComponent("shared/\(code).json")
            if !FileManager.default.fileExists(atPath: file.path) { try Data(#"{"code":"\#(code)","strings":{}}"#.utf8).write(to: file) }
        }
        L.start(saved: nil, forced: "en", directory: locales)
        XCTAssertTrue(Set(L.languages.map(\.code)).isSuperset(of: ["en", "es", "it", "hu", "de"]))
        for code in L.languages.map(\.code) {
            L.start(saved: code, directory: locales)
            XCTAssertEqual(L.code, code)
            let formatter = DateFormatter()
            formatter.locale = L.dateLocale
            formatter.setLocalizedDateFormatFromTemplate("EEEMMMd")
            for style in [nil, try looks().first { $0.name == "rounded" }?.style] {
                Palette.style = style
                let font: [NSAttributedString.Key: Any] = [.font: Palette.font(ofSize: 11)]
                let dates = (0..<366).map { formatter.string(from: Date(timeIntervalSince1970: 1_767_268_800 + Double($0) * 86400)) }
                let longest = try XCTUnwrap(dates.max { ($0 as NSString).size(withAttributes: font).width < ($1 as NSString).size(withAttributes: font).width })
                for count in [5, 11, 13] {
                    let (view, window) = panel(style, tabs: count, name: "Alexandra", date: longest)
                    defer { window.close() }
                    try check(view, "\(code), \(longest), \(count) tabs")
                }
            }
        }
    }

    /// Clicks, the indicator and a drag in edit mode go by the tabs as they stand, not by their usual width.
    func testNarrowTabsTakeClicksAndDragsWhereTheyStand() throws {
        var order: [String] = []
        let (view, window) = panel(nil, tabs: 13, reorder: { order = $0 })
        defer { window.close() }
        let bar = view.tabBar, width = tabs(view)[0].frame.width
        XCTAssertLessThan(width, 40)
        for (index, tab) in tabs(view).enumerated() {
            for x in [tab.frame.minX + 0.5, tab.frame.midX, tab.frame.maxX - 0.5] {
                XCTAssertTrue(bar.hitTest(bar.convert(NSPoint(x: x, y: tab.frame.midY), to: view))?.isDescendant(of: tab) == true, "tab \(index) does not take a click at \(x)")
            }
            view.select(index == 0 ? "home" : index == 1 ? "search" : "tab-\(index)", animated: true)
            XCTAssertEqual(try indicator(view).frame, tab.frame, "the indicator is not on tab \(index)")
        }
        // The fifth tab goes two places on.
        view.setEditing(true, onHome: true)
        func mouse(_ type: NSEvent.EventType, _ x: CGFloat) throws -> NSEvent {
            try XCTUnwrap(NSEvent.mouseEvent(with: type, location: bar.convert(NSPoint(x: x, y: bar.bounds.midY), to: nil), modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime,
                                             windowNumber: window.windowNumber, context: nil, eventNumber: 0, clickCount: 1, pressure: 1))
        }
        let start = tabs(view)[4].frame.midX, strip = bar.frame
        bar.mouseDown(with: try mouse(.leftMouseDown, start))
        for step in 1...4 { bar.mouseDragged(with: try mouse(.leftMouseDragged, start + CGFloat(step) * (width + 2) / 2)) }
        bar.mouseUp(with: try mouse(.leftMouseUp, start + 2 * (width + 2)))
        XCTAssertEqual(order, [2, 3, 5, 6, 4, 7, 8, 9, 10, 11, 12].map { "tab-\($0)" })
        view.layoutSubtreeIfNeeded()
        XCTAssertEqual(bar.frame, strip, "the strip moves with a new order")
        try check(view, "a new order")
    }

    func testSwitchesLeaveJustOneBodyEvenWhenReversedBeforeTheNextFrame() throws {
        let (view, window) = panel(nil, tabs: 3)
        defer { window.close() }
        let first = NSView()
        let second = TabPageView(id: "second", title: "Second", content: NSView())
        let third = TabPageView(id: "third", title: "Third", content: NSView())
        view.show(first, direction: 0, animated: false)
        let host = try XCTUnwrap(first.superview)
        for body in [second, third, second, first] {
            view.show(body, direction: 1, animated: true)
            XCTAssertEqual(host.subviews, [body])
            let fade = try XCTUnwrap(body.layer?.animation(forKey: "enter.opacity"))
            XCTAssertEqual(fade.duration, Motion.moves ? 0.15 : Motion.crossfadeDuration)
            XCTAssertEqual(body.layer?.animation(forKey: "enter.transform") != nil, Motion.moves)
        }
        view.show(second, direction: -1, animated: false)
        XCTAssertEqual(host.subviews, [second])
        XCTAssertNil(second.layer?.animation(forKey: "enter.opacity"))
        XCTAssertNil(second.layer?.animation(forKey: "enter.transform"))
    }

    func testIndicatorUsesTheOpeningSpringAndStopsForInstantSelections() throws {
        let (view, window) = panel(nil, tabs: 3)
        defer { window.close() }
        let layer = try XCTUnwrap(indicator(view).layer)
        func springs() -> [CASpringAnimation] {
            (layer.animationKeys() ?? []).compactMap { layer.animation(forKey: $0) as? CASpringAnimation }
        }
        view.select("search", animated: true)
        view.select("home", animated: true)
        if Motion.moves {
            let opening = NotchSurfaceView.Morph.open.spring(momentum: false)
            let expected = Fluid.spring(response: opening.response, dampingRatio: opening.dampingRatio)
            XCTAssertLessThan(opening.dampingRatio, 1)
            XCTAssertEqual(springs().count, 2)
            for spring in springs() {
                XCTAssertTrue(spring.isAdditive)
                XCTAssertEqual(spring.stiffness, expected.stiffness, accuracy: 0.001)
                XCTAssertEqual(spring.damping, expected.damping, accuracy: 0.001)
            }
        }
        view.select("tab-2", animated: false)
        XCTAssertTrue(springs().isEmpty)
        view.select("home", animated: true)
        Motion.userReduced = true
        view.select("search", animated: true)
        XCTAssertTrue(springs().isEmpty)
        XCTAssertEqual(try indicator(view).frame, tabs(view)[1].frame)
    }

    /// A tab comes or goes: the strip is in its new place at once, and nothing in it slides there or moves again.
    func testTheTabStripSettlesInOneStep() throws {
        let store = SettingsStore(directory: directory)
        var settings = GeneralSettings()
        settings.disabledModules = ModuleList.all.map(\.id)
        settings.profileName = "Alexandra"
        XCTAssertTrue(store.save("general", settings))
        let shell = ShellController(store: store, renderOnly: true)
        defer { shell.stop() }
        for index in 0..<11 { shell.registries.tabs.register(ViewContribution(id: "tab-\(index)", title: "\(index)", order: 100 + index) { NSView() }) }
        shell.updateGeneral { $0.setTabVisible("tab-4", false) }
        shell.scrolling.buttonHeld = { false }
        shell.scrolling.followsPages = { true }
        try shell.withDiagnosticLayout(SnapshotViews.virtualDisplay) {
            defer { shell.close(restoreFocus: false) }
            shell.open(keyboard: false, recordAction: false)
            func settled(_ what: String, tabs count: Int, line: UInt = #line) throws {
                shell.panel.contentView?.layoutSubtreeIfNeeded() // as the next frame shows it
                let found = views(in: shell.panel.contentView).compactMap { $0 as? PanelView }
                XCTAssertEqual(found.count, 1, "\(what): two panels", line: line)
                let view = try XCTUnwrap(found.first)
                func places() throws -> [NSRect] { try [view.tabBar.frame] + tabs(view).map(\.frame) + [indicator(view).frame] + view.header.map(\.frame) }
                XCTAssertEqual(tabs(view).count, count, what, line: line)
                let first = try places()
                try check(view, what, line: line)
                for part in try [view.tabBar, indicator(view)] + tabs(view) { XCTAssertEqual(part.layer?.animationKeys()?.filter { $0.hasPrefix("settle") } ?? [], [], "\(what): something slides into place", line: line) }
                view.needsLayout = true
                shell.panel.contentView?.layoutSubtreeIfNeeded()
                RunLoop.main.run(until: Date().addingTimeInterval(0.05))
                XCTAssertEqual(try places(), first, "\(what): the header moves a second time", line: line)
            }
            try settled("open", tabs: 11)
            shell.selectTab("tab-4")
            XCTAssertEqual(shell.activeTab, "tab-4")
            try settled("a hidden tab opened", tabs: 12)
            shell.selectTab("home")
            try settled("the hidden tab left", tabs: 11)
            Motion.fromKeyboard { shell.selectTab("tab-4") }
            try settled("a hidden tab opened by its shortcut", tabs: 12)
            // A swipe leaves it for its neighbour.
            let frame = try XCTUnwrap(shell.expectedFrame)
            ScrollEvents.swipe(.next, at: shell.panel.convertPoint(fromScreen: NSPoint(x: frame.midX, y: frame.midY))).forEach(shell.panel.sendEvent)
            XCTAssertEqual(shell.activeTab, "tab-5")
            try settled("a swipe away from the hidden tab", tabs: 11)
            shell.updateGeneral { $0.disabledModules.removeAll { $0 == "timer" } }
            try settled("a module turned on", tabs: 12)
            shell.updateGeneral { $0.setTabVisible("tab-4", true) }
            try settled("a tab shown again", tabs: 13)
            shell.updateGeneral { $0.disabledModules.append("timer") }
            try settled("a module turned off", tabs: 12)
            Motion.fromKeyboard { shell.selectTab("home") }
            shell.setEditing(true)
            shell.updateGeneral { $0.tabOrder = ["tab-3", "tab-0"] }
            shell.setEditing(false)
            try settled("a new order", tabs: 12)
        }
    }
}
