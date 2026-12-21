import AppKit
import XCTest
@testable import QNotchMacCore
@testable import QNotchMac

final class PictureEntryTests: XCTestCase {
    private let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().deletingLastPathComponent()
        .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
    private var fixtures: URL { root.appendingPathComponent("tests/fixtures/themes/pictures/valid") }
    private var mixed: URL { fixtures.appendingPathComponent("mixed-entries.qnotchpack") }
    private var directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)

    override func setUpWithError() throws {
        _ = NSApplication.shared
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
    }

    override func tearDown() {
        Palette.style = nil
        Motion.userReduced = false
        DisplayOptions.increaseContrastOverride = nil
        DisplayOptions.reduceTransparencyOverride = nil
        try? FileManager.default.removeItem(at: directory)
    }

    private func shell() throws -> ShellController {
        let store = SettingsStore(directory: directory)
        var settings = GeneralSettings()
        settings.disabledModules = ModuleList.all.map(\.id)
        settings.reduceMotion = true
        XCTAssertTrue(store.save("general", settings))
        let shell = ShellController(store: store, renderOnly: true)
        try shell.importTheme(from: mixed)
        return shell
    }

    func testFramesReplaceTheNativeCircleAndRestoreItWhenRemoved() throws {
        Palette.style = try ThemeCollection(contentsOf: fixtures.appendingPathComponent("limits.qnotchpack")).themes.first
        DisplayOptions.increaseContrastOverride = false
        for style in [HoverButton.Style.accentCircle, .plain] {
            let button = HoverButton(symbol: "pause.fill", style: style) {}
            let radius: CGFloat = style == .accentCircle ? 22 : 20
            button.layer?.cornerRadius = radius
            button.frame = CGRect(x: 0, y: 0, width: radius * 2, height: radius * 2)
            XCTAssertNotNil(button.frameImage)
            XCTAssertEqual(button.layer?.cornerRadius, 0)
            DisplayOptions.increaseContrastOverride = true
            button.text = "Pause"
            XCTAssertNil(button.frameImage)
            XCTAssertEqual(button.layer?.cornerRadius, radius)
            DisplayOptions.increaseContrastOverride = false
        }
    }

    func testHideAndRemoveTheModuleWithoutWaitingForAnotherEvent() throws {
        let shell = try shell()
        defer { shell.stop() }
        let source = PillState("agent-waiting", symbol: "sparkles")
        let cell = PillSession(label: "example", waiting: true, done: false, status: "Waiting")
        source.sessions = { [cell] }
        source.set(true, "Waiting")
        shell.registries.states.owner = "example"
        shell.registries.states.register(source)
        shell.chooseStyle("pack-2")
        XCTAssertEqual(shell.pillStates.sessions, [cell])
        shell.updateGeneral { $0.hiddenNotchModules = ["example"] }
        XCTAssertEqual(shell.pillStates.sessions, [])
        XCTAssertEqual(shell.pillStates.state, "rest")
        shell.updateGeneral { $0.hiddenNotchModules = [] }
        XCTAssertEqual(shell.pillStates.sessions, [cell])
        shell.registries.states.removeAll(owner: "example")
        shell.pillStates.refresh()
        XCTAssertTrue(shell.pillStates.sessions.isEmpty)
    }

    func testMediaAndHourStopOnStyleSwitch() throws {
        let shell = try shell()
        defer { shell.stop() }
        let source = PillState("playing", symbol: "music.note")
        source.playback = { PillPlayback(artwork: nil, playing: true, fraction: 0.6) }
        source.set(true, "Playing")
        let ended = PillState("timer-ended", symbol: "timer")
        shell.registries.states.register(source)
        shell.registries.states.register(ended)
        shell.chooseStyle("pack-4")
        let pictures = try XCTUnwrap(Palette.pictures)
        XCTAssertNotNil(source.detailChanged)
        XCTAssertEqual(shell.pillStates.hour, Calendar.current.component(.hour, from: Date()))
        XCTAssertEqual(shell.pillStates.nextBoundary, Calendar.current.dateInterval(of: .hour, for: Date())?.end)
        let view = PictureCoverView()
        shell.registries.covers.attach(view)
        XCTAssertNotNil(view.image)
        XCTAssertFalse(shell.pillStates.timerEnded)
        ended.set(true, "Done")
        shell.pillStates.refresh()
        XCTAssertTrue(shell.pillStates.timerEnded)
        shell.chooseStyle("pack-3")
        XCTAssertNil(view.image)
        XCTAssertNil(shell.pillStates.hour)
        XCTAssertNil(source.detailChanged)
        XCTAssertFalse(pictures.pictures.values.contains { $0.isDecoded })
        shell.chooseStyle("default")
        XCTAssertNil(shell.pillStates.nextBoundary)
        XCTAssertNil(shell.pillStates.playback)
        XCTAssertFalse(shell.surface.parts.isMoving)
    }
}

extension PictureEntryTests {
    func testVisibleArmStepsFromCachedProgressAndHiddenMediaRestoresTheCover() throws {
        let shell = try shell()
        defer { shell.stop() }
        let source = PillState("playing", symbol: "music.note")
        var duration: Double? = 18
        var position: Double = 0
        source.playback = { PillPlayback(artwork: nil, playing: true, fraction: position, seconds: duration) }
        source.set(true, "Playing")
        shell.registries.states.owner = "player"
        shell.registries.states.register(source)
        shell.chooseStyle("pack-4")
        let view = PictureCoverView()
        view.wantsLayer = true
        view.ordinary = NSImage(size: NSSize(width: 8, height: 8))
        view.ordinaryRadius = 9
        shell.registries.covers.attach(view)
        XCTAssertFalse(view.image === view.ordinary)
        // Drain the registration callbacks first. Only the scheduled boundary can move the arm now.
        RunLoop.main.run(until: Date().addingTimeInterval(0.02))
        let first = view.image
        XCTAssertNotNil(shell.pillStates.nextArmStep)
        position = 0.5
        let changed = expectation(description: "One degree from the cached local timeline")
        shell.pillStates.detailChanged = {
            shell.surface.parts.draw()
            changed.fulfill()
        }
        wait(for: [changed], timeout: 2)
        shell.pillStates.detailChanged = { [weak shell] in shell?.surface.parts.draw() }
        XCTAssertFalse(view.image === first)
        shell.open(keyboard: false, recordAction: false)
        XCTAssertNil(shell.pillStates.nextArmStep)
        shell.close(restoreFocus: false)
        XCTAssertNotNil(shell.pillStates.nextArmStep)
        shell.updateGeneral { $0.hiddenNotchModules = ["player"] }
        XCTAssertNil(shell.pillStates.nextArmStep)
        XCTAssertTrue(view.image === view.ordinary)
        XCTAssertEqual(view.layer?.cornerRadius, 9)
        shell.updateGeneral { $0.hiddenNotchModules = [] }
        XCTAssertFalse(view.image === view.ordinary)
        position = 1
        shell.pillStates.refresh()
        XCTAssertNil(shell.pillStates.nextArmStep)
        position = 0
        for length: Double? in [0, nil] {
            duration = length
            shell.pillStates.refresh()
            XCTAssertNil(shell.pillStates.nextArmStep)
        }
        duration = 300
        shell.pillStates.refresh()
        XCTAssertNotNil(shell.pillStates.nextArmStep)
        shell.chooseStyle("default")
        XCTAssertNil(shell.pillStates.nextArmStep)
        XCTAssertTrue(view.image === view.ordinary)
    }

    func testPoolUsesWholeVisibleReadingsAndDoesNotRedrawIdenticalValues() throws {
        let wasDiagnostic = Runtime.diagnostics
        Runtime.diagnostics = true
        defer { Runtime.diagnostics = wasDiagnostic }
        let shell = try shell()
        defer { shell.stop() }
        shell.updateGeneral { $0.setEnabled("stats", true) }
        shell.chooseStyle("pack-2")
        let stats = try XCTUnwrap(shell.module(StatsModule.self))
        let pool = try XCTUnwrap(shell.surface.gradient?.pool)
        stats.set { $0.wingBattery = true; $0.wingCPU = true; $0.wingMemory = true }
        stats.battery.simulate(PowerReading(percent: 75, external: false, charging: false))
        stats.show(StatsSample(cpu: 26, memoryUsed: 2501, memoryTotal: 10000))
        shell.pillStates.refresh()
        XCTAssertEqual(shell.pillStates.level?.fraction, 0.75)
        XCTAssertEqual(shell.pillStates.level?.bubbles, 2)
        stats.set { $0.wingBattery = false }
        shell.pillStates.refresh()
        XCTAssertNil(shell.pillStates.level, "Hidden battery must not fall through to memory")
        XCTAssertNil(pool.fill.path)
        stats.battery.simulate(nil)
        shell.pillStates.refresh()
        XCTAssertEqual(shell.pillStates.level?.fraction, 0.25)
        let path = try XCTUnwrap(pool.fill.path)
        stats.show(StatsSample(cpu: 42, memoryUsed: 2599, memoryTotal: 10000))
        shell.pillStates.refresh()
        XCTAssertTrue(pool.fill.path === path)
        stats.set { $0.wingCPU = false }
        shell.pillStates.refresh()
        XCTAssertEqual(shell.pillStates.level?.bubbles, 1)
        stats.set { $0.wingMemory = false }
        shell.pillStates.refresh()
        XCTAssertNil(shell.pillStates.level)
        for (cpu, count) in [(0, 1), (25, 2), (50, 3), (75, 4), (100, 4)] {
            XCTAssertEqual(PillLevel(0.5, cpu: Double(cpu))?.bubbles, count)
        }
        pool.move(to: CGRect(x: 0, y: 0, width: 120, height: 32))
        pool.set(PillLevel(1.2, cpu: nil))
        XCTAssertEqual(pool.fill.path?.boundingBoxOfPath.height, 32)
        pool.set(PillLevel(-1, cpu: nil))
        XCTAssertNil(pool.fill.path)
        DisplayOptions.reduceTransparencyOverride = false
        DisplayOptions.increaseContrastOverride = false
        XCTAssertEqual(CardView(title: nil, content: NSView()).fill?.alphaComponent, 0.6)
        DisplayOptions.reduceTransparencyOverride = true
        XCTAssertEqual(CardView(title: nil, content: NSView()).fill?.alphaComponent, 1)
        DisplayOptions.increaseContrastOverride = true
        shell.displayOptionsChanged()
        XCTAssertNil(shell.surface.gradient?.pool)
    }
}

extension PictureEntryTests {
    func testWaitingFirstThenTheBoardOrderIncludingReady() throws {
        let diagnostic = Runtime.diagnostics
        Runtime.diagnostics = true
        defer { Runtime.diagnostics = diagnostic }
        let shell = try shell()
        defer { shell.stop() }
        shell.updateGeneral { $0.setEnabled("agents", true) }
        shell.chooseStyle("pack-2")
        let agents = try XCTUnwrap(shell.module(AgentsModule.self))
        func apply(_ event: String, _ id: String, type: String? = nil) {
            agents.apply(AgentEvent(agent: "claude", event: event, session: id, cwd: "/example/" + id, type: type, at: Date().timeIntervalSince1970))
            shell.pillStates.refresh()
        }
        apply("SessionStart", "idle")
        apply("Stop", "done")
        apply("Notification", "wait", type: "permission_prompt")
        let sessions = shell.pillStates.sessions
        XCTAssertEqual(sessions.map(\.label), ["wait", "done", "idle"])
        guard sessions.count == 3 else { return }
        XCTAssertTrue(sessions[0].waiting)
        XCTAssertTrue(sessions[1].done)
        XCTAssertFalse(sessions[2].waiting || sessions[2].done)
        XCTAssertEqual(sessions[2].status, L.t("agents.ready"))
        apply("UserPromptSubmit", "working")
        XCTAssertEqual(shell.pillStates.sessions.map(\.label), ["wait", "working", "done"])
        shell.updateGeneral { $0.setEnabled("agents", false) }
        XCTAssertTrue(shell.pillStates.sessions.isEmpty)
    }

    func testLightInkAndRoundedFaceAreLocalToTheStyle() throws {
        let shell = try shell()
        defer { shell.stop() }
        shell.chooseStyle("pack-3")
        let pictures = try XCTUnwrap(Palette.pictures)
        XCTAssertTrue(pictures.light && pictures.rounded && Palette.isLight)
        XCTAssertEqual(pictures.onAccent, .white)
        XCTAssertEqual(Palette.font(ofSize: 13), NSFont.rounded(13))
        XCTAssertEqual(Palette.plain { Palette.font(ofSize: 13) }, NSFont.systemFont(ofSize: 13))
        let color = pictures.lifted(NotchTheme.Color.white)
        XCTAssertTrue(pictures.surfaces.allSatisfy { color.contrast($0) >= 4.5 })
        XCTAssertTrue((1...20).contains { NotchTheme.Color.white.mix(.black, 0.05 * Double($0)) == color })
        shell.chooseStyle("pack-1")
        XCTAssertFalse(Palette.isLight)
        XCTAssertEqual(Palette.font(ofSize: 13), NSFont.systemFont(ofSize: 13))
    }

    func testRejectsIncompatibleKeysAndInvalidReferencesBeforeInstalling() throws {
        typealias Object = [String: Any]
        let pack = try XCTUnwrap(JSONSerialization.jsonObject(with: Data(contentsOf: mixed)) as? Object)
        let entries = try XCTUnwrap(pack["themes"] as? [Object])
        let dark = entries[1], light = entries[2], shapes = entries[3]
        let parts = try XCTUnwrap(shapes["parts"] as? [Object])
        let media = try XCTUnwrap(parts[0]["media"] as? Object)
        func change(_ base: Object, _ key: String, _ value: Any?) -> Object {
            var next = base
            next[key] = value
            return next
        }
        func invalid(_ entry: Object, line: UInt = #line) throws {
            let bytes = try JSONSerialization.data(withJSONObject: change(pack, "themes", [entries[4], entry]))
            XCTAssertEqual(ThemeCollection.problem(in: bytes)?.error, .collection, line: line)
        }
        for (key, value) in [("appearance", "dark"), ("typeface", "file")] { try invalid(change(dark, key, value)) }
        try invalid(change(dark, "opacity", 99))
        try invalid(change(light, "opacity", 99))
        try invalid(change(light, "level", dark["level"]))
        try invalid(change(light, "accent", "#EEEEEE"))
        try invalid(change(dark, "level", ["fill": "#000000"]))
        try invalid(change(dark, "level", ["fill": "#000000", "edge": "#101010", "extra": "#111111"]))
        for key in ["appearance", "typeface", "level"] {
            try invalid(change(change(entries[0], key, key == "level" ? dark[key] : light[key]), "version", 3))
        }
        for part in parts { try invalid(change(change(shapes, "parts", [part]), "version", 3)) }
        var wrong = Array(repeating: "square", count: 24)
        wrong[23] = "unknown"
        try invalid(change(shapes, "parts", [change(parts[1], "hours", wrong)]))
        for (key, value) in [("panel", ["x": -20, "y": 0]), ("pointer", ["over": "square"]), ("hours", parts[1]["hours"]!),
                             ("pictures", ["playing": "dot"])] as [(String, Any)] {
            try invalid(change(shapes, "parts", [change(parts[0], key, value)]))
        }
        for (key, value) in [("angles", [-181, 0, 0]), ("angles", [0.0, 0.1, 0]), ("arm", "missing"), ("pivot", [0, 13]),
                             ("cover", [1, 1, 0]), ("unknown", 1), ("angles", nil)] as [(String, Any?)] {
            try invalid(change(shapes, "parts", [change(parts[0], "media", change(media, key, value))]))
        }
        // Both pictures are decodable. Only the dark frame reads against white on-accent text.
        var framed = change(light, "pictures", shapes["pictures"])
        framed["frames"] = ["accent": ["picture": "square"]]
        XCTAssertNil(ThemeCollection.problem(in: try JSONSerialization.data(withJSONObject: change(pack, "themes", [framed]))))
        try invalid(change(framed, "frames", ["accent": ["picture": "dot"]]))
    }

    func testSpecificPictureWinsOverTheHourAndMediaAnglesAreClamped() throws {
        let pictures = try XCTUnwrap(ThemeCollection(contentsOf: mixed).themes[3].pictures)
        let media = try XCTUnwrap(pictures.parts[0].media)
        XCTAssertEqual(media.degrees(playing: false, fraction: 0.5), -180)
        XCTAssertEqual(media.degrees(playing: true, fraction: nil), 0)
        XCTAssertEqual(media.degrees(playing: true, fraction: -1), 0)
        XCTAssertEqual(media.degrees(playing: true, fraction: 0.5), 90)
        XCTAssertEqual(media.degrees(playing: true, fraction: 2), 180)
        let part = ThemePart(fromEnd: false, x: 0, y: 0, width: 12, height: 12, pictures: ["rest": "a", "playing": "b"],
                             hours: pictures.parts[1].hours)
        XCTAssertEqual(part.picture(for: "rest", hour: 0), "square")
        XCTAssertEqual(part.picture(for: "paused", hour: 23), "dot")
        XCTAssertEqual(part.picture(for: "playing", hour: 23), "b")
        XCTAssertEqual(part.allPictures, ["a", "b", "square", "dot"])
    }
}

extension PictureEntryTests {
    func testMediaPixelsShowCroppedArtworkUnderTheClockwiseArm() throws {
        func image(_ width: Int, _ height: Int, draw: (CGContext) -> Void) throws -> CGImage {
            let context = try XCTUnwrap(CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                                                  space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue))
            draw(context)
            return try XCTUnwrap(context.makeImage())
        }
        let base = try image(12, 12) { context in
            context.setFillColor(CGColor(gray: 0, alpha: 1))
            context.fill(CGRect(x: 0, y: 0, width: 12, height: 12))
        }
        let arm = try image(12, 12) { context in
            context.setFillColor(red: 1, green: 0, blue: 0, alpha: 1)
            context.fill(CGRect(x: 5, y: 6, width: 2, height: 5))
        }
        let cover = try image(36, 12) { context in
            context.setFillColor(CGColor(gray: 1, alpha: 1))
            context.fill(CGRect(x: 12, y: 0, width: 12, height: 12))
        }
        let media = ThemePart.Media(arm: "pointer", cover: CGRect(x: 0, y: 0, width: 12, height: 12),
                                    pivot: CGPoint(x: 6, y: 6), parked: 0, start: 0, end: 180)
        let part = ThemePart(fromEnd: false, x: 0, y: 0, width: 12, height: 12, pictures: ["rest": "base"], media: media)
        func render(ended: Bool, art: CGImage?) throws -> CGImage {
            let playback = PillPlayback(artwork: art.map { NSImage(cgImage: $0, size: .zero) }, playing: true, fraction: 0.5)
            return try XCTUnwrap(PictureMedia.image(part: part, media: media, base: base, arm: arm, playback: playback, ended: ended, scale: 1))
        }
        func pixel(_ image: CGImage, _ x: Int, _ y: Int) throws -> [UInt8] {
            let bytes = try XCTUnwrap(image.dataProvider?.data) as Data
            let i = y * image.bytesPerRow + x * 4
            return Array(bytes[i..<(i + 3)])
        }
        let playing = try render(ended: false, art: cover)
        XCTAssertEqual(try pixel(playing, 0, 0), [0, 0, 0], "Round crop")
        XCTAssertEqual(try pixel(playing, 2, 6), [255, 255, 255], "Center crop rather than stretching")
        XCTAssertEqual(try pixel(playing, 9, 6), [255, 0, 0], "Clockwise from noon to three")
        let parked = try render(ended: true, art: nil)
        XCTAssertEqual(try pixel(parked, 9, 6), [0, 0, 0], "No artwork leaves the base")
        XCTAssertEqual(try pixel(parked, 6, 2), [255, 0, 0], "Timer end parks the arm")
    }
}

extension PictureEntryTests {
    private func keyTheme(version: Int = 4) throws -> NotchTheme {
        let collection = try JSONSerialization.jsonObject(with: Data(contentsOf: fixtures.appendingPathComponent("limits.qnotchpack"))) as? [String: Any]
        var entry = try XCTUnwrap((collection?["themes"] as? [[String: Any]])?.first)
        entry["version"] = version
        entry["pill"] = ["content": "keys"]
        entry["parts"] = nil
        let data = try JSONSerialization.data(withJSONObject: ["version": 2, "name": "Sample", "themes": [entry]])
        let pack = try ThemeCollection(data: data)
        let theme = try XCTUnwrap(pack.themes.first)
        XCTAssertTrue(theme.pictures?.prepare() == true)
        return theme
    }

    func testKeysKeepTheLiveSegmentsAndTheirActions() throws {
        XCTAssertThrowsError(try keyTheme(version: 3))
        Palette.style = try keyTheme()
        let registry = Registry<SegmentContribution>()
        let summary = AgentPillView()
        summary.update(text: "Example needs you", needsYou: true)
        registry.owner = "sessions"
        registry.register(SegmentContribution(id: "summary", order: 0, slot: .trailing,
                                              destination: .tab("sessions"), destinationLabel: "Show") { summary })
        let media = MediaPillView()
        media.isHidden = false
        registry.owner = "player"
        registry.register(SegmentContribution(id: "player", order: 0, slot: .leading) { media })
        let strip = StatusStrip()
        var pressed = ""
        strip.build(registry, opacity: 1) { pressed = $0 }
        XCTAssertNil(strip.stateLine)
        _ = strip.measure(SnapshotViews.notchedDisplay, hidden: [], peeking: false)
        XCTAssertTrue(strip.leading.arrangedSubviews.first?.subviews.first === media)
        let slot = try XCTUnwrap(strip.trailing.arrangedSubviews.first as? SegmentSlotView)
        XCTAssertTrue(slot.subviews.first === summary)
        XCTAssertTrue(slot.accessibilityPerformPress())
        XCTAssertEqual(pressed, "summary")
        XCTAssertEqual(slot.accessibilityLabel(), "Show")
        XCTAssertGreaterThan(slot.fittingSize.width, summary.fittingSize.width)
        XCTAssertEqual(slot.keySlot, "accent")
        XCTAssertTrue(summary.onAccentKey)
        _ = strip.measure(SnapshotViews.notchedDisplay, hidden: [], peeking: false, game: true)
        XCTAssertNil(slot.keySlot)
        XCTAssertFalse(summary.onAccentKey)
        summary.update(text: "2 working", needsYou: false)
        _ = strip.measure(SnapshotViews.notchedDisplay, hidden: [], peeking: false)
        XCTAssertEqual(slot.keySlot, "control")
        XCTAssertEqual(summary.accessibilityLabel(), L.t("agents.agents-summary", "2 working"))
        // A segment that exactly fills its wing stays visible, even without room for a key.
        let full = Registry<SegmentContribution>()
        let content = NSView()
        size(content, width: 150, height: 16)
        full.register(SegmentContribution(id: "full", order: 0, slot: .leading) { content })
        let tight = StatusStrip()
        tight.build(full, opacity: 1) { _ in }
        XCTAssertEqual(tight.measure(nil, hidden: [], peeking: false), 150)
        let fullSlot = try XCTUnwrap(tight.leading.arrangedSubviews.first as? SegmentSlotView)
        XCTAssertFalse(fullSlot.isHidden)
        XCTAssertNil(fullSlot.keySlot)
        _ = strip.measure(SnapshotViews.notchedDisplay, hidden: ["sessions"], peeking: false)
        XCTAssertTrue(slot.isHidden)
    }

    func testFramedTextKeepsBreathingRoomEvenWithCompactPadding() throws {
        Palette.style = try ThemeCollection(contentsOf: fixtures.appendingPathComponent("limits.qnotchpack")).themes.first
        let button = HoverButton("Sample", style: .plain) {}
        button.padding = .zero
        button.frame.size = button.intrinsicContentSize
        XCTAssertNotNil(button.frameImage)
        XCTAssertGreaterThanOrEqual(button.bounds.width, button.attributedTitle.size().width + 20)
        XCTAssertGreaterThanOrEqual(button.bounds.height, button.attributedTitle.size().height + 10)
        let framed = button.intrinsicContentSize
        let theme = Palette.style
        Palette.style = nil
        button.isEnabled = false
        XCTAssertNil(button.frameImage)
        XCTAssertLessThan(button.intrinsicContentSize.height, framed.height)
        Palette.style = theme
        button.isEnabled = true
        XCTAssertEqual(button.intrinsicContentSize, framed)
        XCTAssertNotNil(button.frameImage)
        let icon = HoverButton(symbol: "arrow.clockwise", style: .icon, symbolSize: 11) {}
        icon.frame.size = icon.intrinsicContentSize
        icon.isEnabled = false
        XCTAssertEqual(icon.bounds.size, CGSize(width: 32, height: 30))
        XCTAssertTrue(icon.bounds.contains(icon.face))
        XCTAssertNotNil(icon.frameImage)
        XCTAssertEqual(icon.layer?.cornerRadius, 0)
    }
}

extension PictureEntryTests {
    func testMovingTheArmUsesASeparatePivotAndStopsOnRemoval() throws {
        let shell = try shell()
        defer { shell.stop() }
        shell.updateGeneral { $0.reduceMotion = false }
        guard Motion.moves else { throw XCTSkip("System motion is disabled") }
        var fraction: Double = 0.1
        let source = PillState("playing", symbol: "music.note")
        source.playback = { PillPlayback(artwork: nil, playing: true, fraction: fraction) }
        shell.registries.states.register(source)
        shell.chooseStyle("pack-4")
        let view = PictureCoverView(frame: CGRect(x: 0, y: 0, width: 120, height: 96))
        view.wantsLayer = true
        shell.registries.covers.attach(view)
        let arm = try XCTUnwrap(view.layer?.sublayers?.first(where: { $0.name == "picture.clip" })?.sublayers?.first)
        XCTAssertNil(arm.animation(forKey: "turn"))
        let pivot = arm.position
        fraction = 0.8
        shell.pillStates.refresh()
        XCTAssertEqual(arm.animation(forKey: "turn")?.duration, 0.24)
        XCTAssertEqual(arm.position, pivot)
        let turn = try XCTUnwrap(arm.animation(forKey: "turn") as? CABasicAnimation)
        XCTAssertEqual(try XCTUnwrap(turn.fromValue as? Double), -0.1 * .pi, accuracy: 0.001)
        XCTAssertEqual(try XCTUnwrap(turn.toValue as? Double), -0.8 * .pi, accuracy: 0.001)
        shell.updateGeneral { $0.reduceMotion = true }
        XCTAssertNil(arm.animation(forKey: "turn"))
        XCTAssertNil(view.layer?.sublayers?.first(where: { $0.name == "picture.clip" }))
        shell.updateGeneral { $0.reduceMotion = false }
        fraction = 0.2
        shell.pillStates.refresh()
        shell.chooseStyle("default")
        XCTAssertNil(arm.animation(forKey: "turn"))
        XCTAssertNil(view.layer?.sublayers?.first(where: { $0.name == "picture.clip" }))
    }

    func testWaterDoesNotJumpWhenRetargeted() throws {
        let reduced = Motion.userReduced
        defer { Motion.userReduced = reduced }
        guard Motion.moves else { throw XCTSkip("System motion is disabled") }
        let colors = try XCTUnwrap(ThemeCollection(contentsOf: mixed).themes[1].pictures?.level)
        var now = 0.0
        let pool = PictureLevel(colors, scale: 1, clock: { now })
        pool.lowPower = false
        pool.move(to: CGRect(x: 0, y: 0, width: 200, height: 100))
        pool.set(PillLevel(0.2, cpu: nil))
        pool.set(PillLevel(0.9, cpu: nil))
        XCTAssertLessThan(try XCTUnwrap(pool.fill.path).boundingBoxOfPath.height, 30)
        now += 0.16
        pool.step()
        let halfway = try XCTUnwrap(pool.fill.path).boundingBoxOfPath.height
        XCTAssertTrue((22...85).contains(halfway))
        pool.set(PillLevel(0.1, cpu: nil))
        XCTAssertEqual(try XCTUnwrap(pool.fill.path).boundingBoxOfPath.height, halfway, accuracy: 3)
        now += 1.8
        pool.step()
        XCTAssertFalse(pool.isResponding)
        XCTAssertTrue(pool.isMoving)
        XCTAssertEqual(pool.fraction, 0.1, accuracy: 0.0001)
        Motion.userReduced = true
        pool.set(PillLevel(0.9, cpu: nil))
        XCTAssertFalse(pool.isMoving)
        XCTAssertEqual(try XCTUnwrap(pool.fill.path).boundingBoxOfPath.height, 90, accuracy: 5)
    }
}

extension PictureEntryTests {
    func testWavesCoverBothEdgesAndPreserveArea() {
        for depth: CGFloat in [0, 0.1, 21, 50, 92, 99.9, 100] {
            for phase: CGFloat in [0, 0.45, 1.9, 3.9, 6] {
                let heights = PictureLevel.heights(depth: depth, height: 100, tilt: sin(phase), phase: phase, wave: 3)
                XCTAssertTrue(heights.allSatisfy { $0 >= 0 && $0 <= 100 })
                let integral = zip(heights, heights.dropFirst()).reduce(0.0) { $0 + ($1.0 + $1.1) / 2 }
                XCTAssertEqual(integral / CGFloat(heights.count - 1), depth, accuracy: 0.00001)
            }
        }
    }

    func testWaterTiltsAgainstAccelerationAndStopsIntegratingWhenSettled() throws {
        guard Motion.moves else { throw XCTSkip("System motion is disabled") }
        var now = 0.0
        let colors = try XCTUnwrap(ThemeCollection(contentsOf: mixed).themes[1].pictures?.level)
        let pool = PictureLevel(colors, scale: 2, clock: { now })
        pool.lowPower = false
        let pill = CGRect(x: 0, y: 0, width: 240, height: 32)
        pool.move(to: pill)
        pool.set(PillLevel(0.5, cpu: 52))
        XCTAssertFalse(pool.isResponding)
        XCTAssertTrue(pool.isMoving)
        let right = pill.offsetBy(dx: 20, dy: 0)
        pool.move(to: right)
        now += 0.04
        pool.step()
        XCTAssertLessThan(pool.tilt, 0)
        XCTAssertEqual(pool.fill.path?.boundingBoxOfPath.minX, right.minX)
        XCTAssertEqual(pool.fill.path?.boundingBoxOfPath.maxX, right.maxX)
        now += 2
        pool.step()
        XCTAssertFalse(pool.isResponding)
        XCTAssertTrue(pool.isMoving)
        XCTAssertEqual(pool.tilt, 0)
        pool.move(to: CGRect(x: 0, y: 0, width: 700, height: 400), expanded: true)
        now += 3
        pool.step()
        XCTAssertTrue(pool.isMoving)
        let first = try XCTUnwrap(pool.edge.path)
        now += 0.6
        pool.step()
        XCTAssertNotEqual(pool.edge.path, first)
        pool.visible = false
        XCTAssertFalse(pool.isMoving)
        pool.visible = true
        XCTAssertTrue(pool.isMoving)
        pool.move(to: right)
        XCTAssertTrue(pool.isMoving)
        now += 2
        pool.step()
        XCTAssertFalse(pool.isResponding)
        XCTAssertTrue(pool.isMoving)
        pool.move(to: pill, expanded: true)
        pool.set(nil)
        XCTAssertFalse(pool.isMoving)
        XCTAssertNil(pool.edge.path)
    }

    func testFineArtworkIsFilteredOnBothPixelGrids() throws {
        let context = try XCTUnwrap(CGContext(data: nil, width: 256, height: 256, bitsPerComponent: 8, bytesPerRow: 0,
                                              space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue))
        context.setFillColor(gray: 1, alpha: 1)
        for x in stride(from: 0, to: 256, by: 2) { context.fill(CGRect(x: x, y: 0, width: 1, height: 256)) }
        let source = try XCTUnwrap(context.makeImage())
        for scale: CGFloat in [1, 2] {
            let sample = PictureRaster.sample(source, size: CGSize(width: 32, height: 32), scale: scale)
            XCTAssertEqual(sample.width, 32 * Int(scale))
            let bytes = try XCTUnwrap(sample.dataProvider?.data) as Data
            for x in 2..<(sample.width - 2) {
                XCTAssertEqual(Int(bytes[2 * sample.bytesPerRow + x * 4 + 3]), 128, accuracy: 8)
            }
        }
    }
}

extension PictureEntryTests {
    func testInterruptedTurnStartsAtTheDisplayedAngleAndEndsAtTheNewTarget() throws {
        let overlay = PictureArm()
        let parent = CALayer()
        parent.bounds = CGRect(x: 0, y: 0, width: 120, height: 96)
        let art = try XCTUnwrap(ThemeCollection(contentsOf: mixed).themes[3].pictures?.pictures["dot"]?.image)
        func show(_ degrees: Double, at time: Double, animated: Bool = true) {
            let pose = PictureArm.Pose(image: art, size: CGSize(width: 20, height: 10), pivot: CGPoint(x: 15, y: 2), degrees: degrees)
            overlay.show(pose, on: parent, animated: animated, at: time)
        }
        show(0, at: 0)
        let clip = try XCTUnwrap(parent.sublayers?.first)
        let arm = try XCTUnwrap(clip.sublayers?.first)
        XCTAssertEqual(clip.frame, CGRect(x: 0, y: 18, width: 120, height: 60))
        XCTAssertEqual(arm.position, CGPoint(x: 90, y: 48))
        XCTAssertTrue(clip.masksToBounds)
        show(90, at: 1)
        show(-45, at: 1.12)
        let interrupted = try XCTUnwrap(arm.animation(forKey: "turn") as? CABasicAnimation)
        XCTAssertEqual(try XCTUnwrap(interrupted.fromValue as? Double), -.pi / 4, accuracy: 0.001)
        XCTAssertEqual(try XCTUnwrap(interrupted.toValue as? Double), .pi / 4, accuracy: 0.001)
        XCTAssertEqual(arm.position, CGPoint(x: 90, y: 48))
        show(20, at: 2)
        let later = try XCTUnwrap(arm.animation(forKey: "turn") as? CABasicAnimation)
        XCTAssertEqual(try XCTUnwrap(later.fromValue as? Double), .pi / 4, accuracy: 0.001)
        show(0, at: 2.01, animated: false)
        XCTAssertNil(arm.animation(forKey: "turn"))
        XCTAssertEqual(arm.transform.m11, 1, accuracy: 0.00001)
        XCTAssertEqual(arm.transform.m12, 0, accuracy: 0.00001)
    }
}

extension PictureEntryTests {
    func testMediaDoesNotFlyFromTheOriginOnFirstPlacement() throws {
        let theme = try XCTUnwrap(ThemeCollection(contentsOf: mixed).themes[3].pictures)
        let view = PartsView(frame: CGRect(x: 0, y: 0, width: 420, height: 80))
        view.show(theme)
        let layer = try XCTUnwrap(view.layer?.sublayers?.first)
        let pill = CGRect(x: 100, y: 0, width: 220, height: 32)
        view.place(pill: pill, panel: nil, shown: true, spring: (0.25, 1), fades: true)
        XCTAssertNil(layer.animation(forKey: "move"))
        view.place(pill: pill.offsetBy(dx: 30, dy: 0), panel: nil, shown: true, spring: (0.25, 1), fades: true)
        XCTAssertNotNil(layer.animation(forKey: "move"))
    }

    func testKeyPaddingYieldsToTheCombinedPillLimit() throws {
        Palette.style = try keyTheme()
        let registry = Registry<SegmentContribution>()
        for (i, side) in [SegmentSlot.leading, .trailing].enumerated() {
            registry.register(SegmentContribution(id: "item-\(i)", order: i, slot: side) {
                let content = NSView()
                size(content, width: 144, height: 16)
                return content
            })
        }
        let strip = StatusStrip()
        strip.build(registry, opacity: 1) { _ in }
        let frame = CGRect(x: 0, y: 0, width: 352, height: 600)
        let virtual = DisplayLayout(frame: frame, visibleFrame: frame, safeTop: 0, cameraGap: nil)
        for layout in [nil, virtual] {
            _ = strip.measure(layout, hidden: [], peeking: false)
            let used = strip.leading.fittingSize.width + strip.trailing.fittingSize.width + strip.pill.spacing
            XCTAssertLessThanOrEqual(used, 300)
            XCTAssertTrue(strip.leading.fittingSize.width >= 144 && strip.trailing.fittingSize.width >= 144)
        }
    }
}

extension PictureEntryTests {
    func testPoolStartsAtDisplayedMaskAndEndsOnTheFinalRectWhenInterrupted() throws {
        guard Motion.moves else { throw XCTSkip("System motion is disabled") }
        let reduced = Motion.userReduced
        defer { Motion.userReduced = reduced }
        let theme = try ThemeCollection(contentsOf: mixed).themes[1]
        let gradient = SurfaceGradient()
        let pill = CGRect(x: 200, y: 440, width: 240, height: 32)
        let panel = CGRect(x: 0, y: 0, width: 700, height: 472)
        gradient.configure(theme, bounds: panel, band: nil, scale: 2)
        let pool = try XCTUnwrap(gradient.pool)
        pool.lowPower = false
        let start = CGPath(rect: pill, transform: nil), end = CGPath(rect: panel, transform: nil)
        gradient.move(to: pill, path: start)
        pool.set(PillLevel(0.6, cpu: nil))
        gradient.move(to: panel, path: end, collapsed: false, from: start) { key, from, to in
            let change = CABasicAnimation(keyPath: key)
            change.duration = 0.4
            change.fromValue = from
            change.toValue = to
            return change
        }
        XCTAssertEqual(pool.fill.path?.boundingBoxOfPath.width, pill.width)
        Motion.userReduced = true
        gradient.move(to: panel, path: end, collapsed: false)
        XCTAssertEqual(pool.fill.path?.boundingBoxOfPath.width, panel.width)
        XCTAssertFalse(pool.isMoving)
        pool.set(PillLevel(1, cpu: nil))
        XCTAssertEqual(pool.fill.path?.boundingBoxOfPath, panel)
        gradient.move(to: pill, path: start)
        XCTAssertEqual(pool.fill.path?.boundingBoxOfPath, pill)
    }

    func testCoveredSurfaceRetainsItsVisibilityThroughPoolReplacement() throws {
        guard Motion.moves else { throw XCTSkip("System motion is disabled") }
        Palette.style = try ThemeCollection(contentsOf: mixed).themes[1]
        let view = NotchSurfaceView()
        let old = try XCTUnwrap(view.gradient?.pool)
        view.showsPoolMotion = false
        view.applyStyle()
        let pool = try XCTUnwrap(view.gradient?.pool)
        pool.lowPower = false
        XCTAssertFalse(old === pool)
        pool.set(PillLevel(0.5, cpu: 50))
        pool.move(to: CGRect(x: 0, y: 0, width: 400, height: 240), expanded: true)
        XCTAssertFalse(pool.isMoving)
        XCTAssertFalse(pool.visible)
        view.showsPoolMotion = true
        XCTAssertTrue(pool.isMoving)
        Palette.style = nil
        view.applyStyle()
        XCTAssertFalse(pool.isMoving)
        XCTAssertNil(view.gradient)
    }
}

extension PictureEntryTests {
    func testPanelOnlyPartFadesAtItsCardWithoutJoiningThePill() throws {
        let collection = try ThemeCollection(contentsOf: fixtures.appendingPathComponent("panel-only.qnotchpack"))
        let theme = try XCTUnwrap(collection.themes.first?.pictures)
        XCTAssertTrue(theme.prepare())
        let view = PartsView()
        view.show(theme)
        let pill = CGRect(x: 100, y: 200, width: 190, height: 32)
        let panel = CGRect(x: 0, y: 10, width: 400, height: 222)
        let spot = CGPoint(x: -60, y: 80)
        let rect = CGRect(x: 340, y: 140, width: 12, height: 12)
        let layer = try XCTUnwrap(view.layer?.sublayers?.first)
        XCTAssertNil(PartsView.bounds(theme, pill: pill))
        view.place(pill: pill, panel: nil, shown: true, spring: nil, fades: false)
        XCTAssertEqual(layer.opacity, 0)
        XCTAssertFalse(view.covers(CGPoint(x: 255, y: 225)))
        for open in [true, false] {
            let spring = (open ? NotchSurfaceView.Morph.open : .close).spring(momentum: false)
            view.place(pill: pill, panel: open ? (panel, [spot]) : nil, shown: true, spring: spring, fades: true)
            XCTAssertEqual(layer.frame, rect)
            XCTAssertEqual(layer.opacity, open ? 1 : 0)
            XCTAssertNil(layer.animation(forKey: "move"))
            if Motion.moves {
                let fade = try XCTUnwrap(layer.animation(forKey: "fade") as? CAKeyframeAnimation)
                let values = try XCTUnwrap(fade.values as? [NSNumber])
                XCTAssertEqual(values.first?.intValue, open ? 0 : 1)
                XCTAssertEqual(values.last?.intValue, open ? 1 : 0)
                XCTAssertTrue(values.contains { $0.doubleValue > 0 && $0.doubleValue < 1 })
            }
        }
        Motion.userReduced = true
        view.place(pill: pill, panel: (panel, [spot]), shown: true, spring: nil, fades: true)
        XCTAssertNil(layer.animation(forKey: "fade"))
        XCTAssertEqual(layer.opacity, 1)
        view.place(pill: pill, panel: (panel, [nil]), shown: true, spring: nil, fades: true)
        XCTAssertEqual(layer.opacity, 0)
        view.place(pill: pill, panel: (panel, [spot]), shown: false, spring: nil, fades: false)
        XCTAssertEqual(layer.opacity, 0)
    }

    func testFramedButtonCentersTextOnTheWholeFaceOnBothGrids() throws {
        Palette.style = try keyTheme()
        for scale: CGFloat in [1, 2] {
            for style in [HoverButton.Style.plain, .accent] {
                let button = HoverButton("Sample", style: style) {}
                button.frame.size = CGSize(width: 124, height: 33)
                let image = try XCTUnwrap(button.frameImage)
                let title = button.attributedTitle
                func pixels(reference: Bool) throws -> Data {
                    let bitmap = try XCTUnwrap(NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: Int(button.bounds.width * scale),
                        pixelsHigh: Int(button.bounds.height * scale), bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true,
                        isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0))
                    bitmap.size = button.bounds.size
                    NSGraphicsContext.saveGraphicsState()
                    defer { NSGraphicsContext.restoreGraphicsState() }
                    NSGraphicsContext.current = try XCTUnwrap(NSGraphicsContext(bitmapImageRep: bitmap))
                    if reference {
                        NSImage(cgImage: image, size: button.bounds.size).draw(in: button.bounds, from: .zero, operation: .sourceOver,
                                                                             fraction: 1, respectFlipped: true, hints: nil)
                        let box = CGRect(x: floor((button.bounds.width - ceil(title.size().width)) / 2),
                                         y: (button.bounds.height - title.size().height) / 2,
                                         width: ceil(title.size().width), height: title.size().height)
                        title.draw(with: box, options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine])
                    } else { button.draw(button.bounds) }
                    return Data(bytes: try XCTUnwrap(bitmap.bitmapData), count: bitmap.bytesPerRow * bitmap.pixelsHigh)
                }
                XCTAssertEqual(try pixels(reference: false), try pixels(reference: true), "Scale \(scale), \(style)")
            }
        }
    }

    func testCardSlicesAreMinimumSideInsetsOnlyForVersionFour() throws {
        let themes = try ThemeCollection(contentsOf: fixtures.appendingPathComponent("wide-card.qnotchpack")).themes
        for style in [themes[0], themes[1], nil] {
            Palette.style = style
            for padding: CGFloat in [14, 30] {
                let body = NSView()
                let card = CardView(title: "Sample", content: body, padding: padding)
                card.frame.size = CGSize(width: 230, height: 100)
                card.layoutSubtreeIfNeeded()
                let title = try XCTUnwrap(card.title)
                let sliced = style?.version == 4
                for view in [body, title] {
                    let box = view.alignmentRect(forFrame: view.frame)
                    XCTAssertEqual(box.minX, max(padding, sliced ? 28 : 0))
                    XCTAssertEqual(card.bounds.maxX - box.maxX, max(padding, sliced ? 24 : 0))
                }
                XCTAssertEqual(card.isFlipped ? title.frame.minY : card.bounds.maxY - title.frame.maxY, padding)
                XCTAssertEqual(card.isFlipped ? card.bounds.maxY - body.frame.maxY : body.frame.minY, padding)
            }
        }
    }
}

extension PictureEntryTests {
    func testSlotCountChangesOnThePillAndInThePanelAtTheSameLevel() throws {
        let colors = try XCTUnwrap(ThemeCollection(contentsOf: mixed).themes[1].pictures?.level)
        let pool = PictureLevel(colors, scale: 2)
        pool.lowPower = true
        for expanded in [false, true] {
            pool.move(to: CGRect(x: 0, y: 0, width: 400, height: expanded ? 400 : 32), expanded: expanded)
            for (cpu, slots) in [(nil, 1), (24.99, 1), (25, 2), (49.99, 2), (50, 3), (74.99, 3), (75, 4),
                                 (100, 4), (0, 1), (.nan, 1)] as [(Double?, Int)] {
                pool.set(PillLevel(0.5, cpu: cpu))
                XCTAssertEqual(pool.bubbles.count, expanded ? slots : min(2, slots))
            }
        }
    }

    func testRepeatingWavesAndIndependentBubbleTripsUseCappedSteps() throws {
        guard Motion.moves else { throw XCTSkip("System motion is disabled") }
        let colors = try XCTUnwrap(ThemeCollection(contentsOf: mixed).themes[1].pictures?.level)
        for expanded in [false, true] {
            let pool = PictureLevel(colors, scale: 2, clock: { 0 })
            pool.lowPower = false
            let area = CGRect(x: 12, y: 30, width: 400, height: expanded ? 400 : 32)
            pool.move(to: area, expanded: expanded)
            pool.set(PillLevel(0.5, cpu: 80))
            XCTAssertFalse(pool.isResponding)
            let wave = try XCTUnwrap(pool.edge.animation(forKey: "path") as? CAKeyframeAnimation)
            XCTAssertEqual(wave.duration, 5.6, accuracy: 0.0001)
            XCTAssertEqual(wave.calculationMode, .discrete)
            XCTAssertEqual(wave.preferredFrameRateRange.maximum, expanded ? 30 : 12)
            let paths = try XCTUnwrap(wave.values as? [CGPath])
            XCTAssertLessThanOrEqual(Double(paths.count), wave.duration * (expanded ? 30 : 12) + 1e-8)
            let edge = paths.map { $0.currentPoint.y }
            let amplitude = (try XCTUnwrap(edge.max()) - XCTUnwrap(edge.min())) / 2
            XCTAssertEqual(amplitude, expanded ? 3.5 : 1.2, accuracy: 0.01)
            XCTAssertEqual(pool.bubbles.count, expanded ? 4 : 2)
            for (i, bubble) in pool.bubbles.enumerated() {
                let wobble = try XCTUnwrap(bubble.ring.animation(forKey: "position.x") as? CAKeyframeAnimation)
                let offsets = try XCTUnwrap(wobble.values as? [NSNumber]).map(\.doubleValue)
                let amplitude = expanded ? 1.5 : 0.8
                XCTAssertEqual(try XCTUnwrap(offsets.max()), amplitude, accuracy: 0.01)
                XCTAssertEqual(offsets[0], amplitude * sin(2 * .pi * Double(i) * 0.37), accuracy: 0.001)
                XCTAssertEqual(wobble.duration, 2)
                let radius = try XCTUnwrap(bubble.ring.path).boundingBoxOfPath.width / 2
                let expected: CGFloat = expanded ? [4.0, 3.0, 3.6, 2.6][i] : [2.4, 1.8][i]
                XCTAssertEqual(radius, expected, accuracy: 0.001)
                XCTAssertEqual(bubble.ring.lineWidth, 1)
                XCTAssertEqual(bubble.ring.strokeColor, CGColor(gray: 1, alpha: 0.45))
                XCTAssertEqual(bubble.ring.fillColor, CGColor(gray: 1, alpha: 0.08))
                let light = try XCTUnwrap(bubble.ring.sublayers?.first as? CAShapeLayer)
                XCTAssertEqual(light.fillColor, CGColor(gray: 1, alpha: 0.75))
                let highlight = try XCTUnwrap(light.path).boundingBoxOfPath
                XCTAssertEqual(highlight.width, 0.6 * radius, accuracy: 0.001)
                XCTAssertEqual(highlight.midX, -0.35 * radius, accuracy: 0.001)
                XCTAssertEqual(highlight.midY, 0.35 * radius, accuracy: 0.001)
            }
        }
    }

    func testBubblesRiseOnceThenRestAndChangeLanes() throws {
        for expanded in [false, true] {
            let cycle = PoolCycle(expanded: expanded)
            let fps = expanded ? 30 : 12
            // A shallow pool uses the ordinary speed. A deep panel needs a faster rise.
            for depth: CGFloat in expanded ? [120, 400] : [16] {
                for i in 0..<(expanded ? 4 : 2) {
                    let bubble = PictureBubble(index: i, scale: 2)
                    bubble.place(width: 400, depth: depth, open: expanded ? 1 : 0, time: 0, cycle: cycle)
                    let period = [15, 19, 17, 21][i]
                    let shift = 0.37 * Double(i) * Double(period)
                    let lanes = try XCTUnwrap(bubble.lane.animation(forKey: "position.x") as? CAKeyframeAnimation)
                    XCTAssertEqual(lanes.duration, Double(5 * period))
                    XCTAssertEqual(lanes.timeOffset, shift, accuracy: 0.0001)
                    let positions = try XCTUnwrap(lanes.values as? [NSNumber]).map(\.doubleValue)
                    XCTAssertEqual(positions.count, 5)
                    for n in positions.indices {
                        let lane = [0.16, 0.64, 0.32, 0.80, 0.48][(n + 2 * i) % 5]
                        XCTAssertEqual(positions[n], (lane + 0.04 * Double(i)) * 400, accuracy: 0.0001)
                        XCTAssertNotEqual(positions[n], positions[(n + 1) % positions.count])
                    }

                    let rise = try XCTUnwrap(bubble.ring.animation(forKey: "position.y") as? CAKeyframeAnimation)
                    let fade = try XCTUnwrap(bubble.ring.animation(forKey: "opacity") as? CAKeyframeAnimation)
                    for track in [rise, fade] {
                        XCTAssertEqual(track.calculationMode, .discrete)
                        XCTAssertEqual(track.duration, Double(period))
                        XCTAssertEqual(track.timeOffset, shift.truncatingRemainder(dividingBy: Double(period)), accuracy: 0.0001)
                        XCTAssertEqual(track.values?.count, period * fps)
                    }
                    let y = try XCTUnwrap(rise.values as? [NSNumber]).map(\.doubleValue)
                    let alpha = try XCTUnwrap(fade.values as? [NSNumber]).map(\.doubleValue)
                    let radius = try XCTUnwrap(bubble.ring.path).boundingBoxOfPath.width / 2
                    let speed = max(expanded ? 16 : 6, (depth - 2 + radius) / Double(period - 3))
                    XCTAssertEqual(y[0], -radius, accuracy: 0.0001)
                    XCTAssertEqual((y[1] - y[0]) * Double(fps), speed, accuracy: 0.0001)
                    XCTAssertTrue(alpha.suffix(3 * fps).allSatisfy { $0 == 0 })
                    XCTAssertTrue(alpha.contains { $0 > 0 && $0 < 1 })
                    for j in y.indices {
                        let remaining = max(0, depth - 2 + radius - Double(j) / Double(fps) * speed)
                        XCTAssertEqual(y[j], depth - 2 - remaining, accuracy: 0.0001)
                        XCTAssertEqual(alpha[j], min(1, remaining / 4), accuracy: 0.0001)
                    }
                }
            }
        }
    }

    func testSimultaneousBubblesStayInSeparateColumnsForTwoMinutes() {
        let width: CGFloat = 700
        let bubbles = (0..<4).map { PictureBubble(index: $0, scale: 2) }
        var closest = CGFloat.infinity
        for frame in 0..<(120 * 30) {
            let time = Double(frame) / 30
            let positions = bubbles.compactMap { bubble -> CGFloat? in
                bubble.place(width: width, depth: 400, open: 1, time: time, cycle: nil)
                guard bubble.ring.opacity > 0 else { return nil }
                return bubble.lane.position.x + bubble.ring.position.x
            }.sorted()
            for (left, right) in zip(positions, positions.dropFirst()) {
                closest = min(closest, right - left)
            }
        }
        XCTAssertTrue(closest.isFinite)
        // Both rings can wobble 1.5 points toward each other.
        XCTAssertGreaterThanOrEqual(closest, 0.04 * width - 2 * 1.5)
    }

    func testNewSlotJoinsTheClockWithoutRestartingAnExistingRise() throws {
        guard Motion.moves else { throw XCTSkip("System motion is disabled") }
        var now = 15.5
        let colors = try XCTUnwrap(ThemeCollection(contentsOf: mixed).themes[1].pictures?.level)
        let pool = PictureLevel(colors, scale: 1, clock: { now })
        pool.lowPower = false
        pool.move(to: CGRect(x: 0, y: 0, width: 400, height: 32))
        pool.set(PillLevel(0.5, cpu: 0))
        let first = try XCTUnwrap(pool.bubbles.first)
        let path = try XCTUnwrap(pool.fill.path)
        XCTAssertEqual(first.lane.position.x, 400 * 0.64, accuracy: 0.001)
        XCTAssertEqual(first.ring.position.y, 0.6, accuracy: 0.001)
        now = 31.5
        pool.set(PillLevel(0.5, cpu: 25))
        XCTAssertTrue(pool.fill.path === path)
        XCTAssertTrue(pool.bubbles.first === first)
        let second = try XCTUnwrap(pool.bubbles.last)
        XCTAssertEqual(second.lane.position.x, 400 * 0.52, accuracy: 0.001)
        XCTAssertEqual(second.ring.position.y, 6 * 0.53 - 1.8, accuracy: 0.001)
        pool.set(PillLevel(0.5, cpu: nil))
        XCTAssertNil(second.lane.superlayer)
        XCTAssertNil(second.lane.animationKeys())
        XCTAssertNil(second.ring.animationKeys())
        XCTAssertTrue(pool.bubbles.first === first)
    }

    func testStillWaterStopsAllLayersAndLeavesTheBubblesAtFixedHeights() throws {
        let colors = try XCTUnwrap(ThemeCollection(contentsOf: mixed).themes[1].pictures?.level)
        let pool = PictureLevel(colors, scale: 1)
        pool.move(to: CGRect(x: 0, y: 0, width: 350, height: 240), expanded: true)
        pool.set(PillLevel(0.6, cpu: 90))
        func settled(_ layer: CALayer) {
            XCTAssertTrue(layer.animationKeys()?.isEmpty ?? true)
            if let mask = layer.mask { settled(mask) }
            layer.sublayers?.forEach(settled)
        }
        func still() {
            XCTAssertFalse(pool.isMoving)
            settled(pool.fill)
            XCTAssertEqual(pool.bubbles.count, 4)
            for (i, bubble) in pool.bubbles.enumerated() {
                let fraction: CGFloat = [0.25, 0.55, 0.40, 0.70][i]
                let lane: CGFloat = [0.16, 0.36, 0.56, 0.76][i]
                XCTAssertEqual(bubble.lane.position.x, 350 * lane, accuracy: 0.001)
                XCTAssertEqual(bubble.ring.position.y, 240 * pool.fraction * fraction, accuracy: 0.001)
                XCTAssertEqual(bubble.ring.opacity, 1)
            }
        }
        pool.lowPower = true
        still()
        pool.lowPower = false
        XCTAssertEqual(pool.isMoving, Motion.moves)
        pool.set(PillLevel(0.8, cpu: 90))
        Motion.userReduced = true
        pool.refreshMotion()
        still()
        Motion.userReduced = false
        pool.refreshMotion()
        XCTAssertEqual(pool.isMoving, Motion.moves)
        pool.visible = false
        still()
        pool.visible = true
        pool.set(nil)
        XCTAssertFalse(pool.isMoving)
        settled(pool.fill)
        XCTAssertTrue(pool.bubbles.isEmpty)
    }

    func testScreenSleepAndStyleChangeStopThePool() throws {
        guard Motion.moves else { throw XCTSkip("System motion is disabled") }
        let shell = try shell()
        defer { shell.stop() }
        shell.updateGeneral { $0.reduceMotion = false }
        let sensor = PillState("battery-low", symbol: "battery.25")
        sensor.level = { PillLevel(0.7, cpu: 25) }
        shell.registries.states.register(sensor)
        shell.chooseStyle("pack-2")
        shell.pillStates.refresh()
        let pool = try XCTUnwrap(shell.surface.gradient?.pool)
        pool.lowPower = false
        XCTAssertTrue(pool.isMoving)
        let center = NSWorkspace.shared.notificationCenter
        center.post(name: NSWorkspace.screensDidSleepNotification, object: nil)
        XCTAssertFalse(pool.isMoving)
        shell.surface.applyStyle()
        let replacement = try XCTUnwrap(shell.surface.gradient?.pool)
        replacement.lowPower = false
        XCTAssertFalse(replacement.isMoving)
        center.post(name: NSWorkspace.sessionDidResignActiveNotification, object: nil)
        center.post(name: NSWorkspace.screensDidWakeNotification, object: nil)
        XCTAssertFalse(replacement.isMoving, "The session is still inactive")
        center.post(name: NSWorkspace.sessionDidBecomeActiveNotification, object: nil)
        XCTAssertTrue(replacement.isMoving)
        shell.chooseStyle("default")
        XCTAssertFalse(replacement.isMoving)
    }
}

extension PictureEntryTests {
    func testPanelOnlyKeepsAbsoluteBoundsAndTrueUsesOrdinaryRoom() throws {
        typealias Object = [String: Any]
        let bytes = try Data(contentsOf: fixtures.appendingPathComponent("panel-only.qnotchpack"))
        let pack = try XCTUnwrap(JSONSerialization.jsonObject(with: bytes) as? Object)
        var entry = try XCTUnwrap((pack["themes"] as? [Object])?.first)
        var part = try XCTUnwrap((entry["parts"] as? [Object])?.first)
        func problem(_ x: Int) throws -> String? {
            part["x"] = x
            entry["parts"] = [part]
            let data = try JSONSerialization.data(withJSONObject: ["version": 2, "name": "Sample", "themes": [entry]])
            return ThemeCollection.problem(in: data)?.at
        }
        for (end, low, high, inner) in [(true, -138, 12, -18), (false, -24, 124, 4)] {
            part["from"] = end ? "end" : "start"
            part["panel"] = ["x": end ? -60 : 60, "y": -6]
            part["pill"] = false
            XCTAssertNil(try problem(low))
            XCTAssertNil(try problem(high))
            XCTAssertEqual(try problem(low - 1), "themes[0].parts[0].x")
            XCTAssertEqual(try problem(high + 1), "themes[0].parts[0].x")
            part["pill"] = true
            XCTAssertNil(try problem(inner))
            XCTAssertEqual(try problem(inner + (end ? -1 : 1)), "themes[0].parts[0].x")
        }
    }
}
