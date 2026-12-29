import AppKit
import XCTest
@testable import QNotchMac
@testable import QNotchMacCore

/// The pace line of the usage views (spec/ai-usage.md, Pace).
final class UsagePaceTests: XCTestCase {
    private let now = Date(timeIntervalSince1970: 1_000_000)
    private let minute = 60.0, hour = 3600.0, day = 86400.0

    private func window(_ label: String, _ used: Double, resets: TimeInterval?, length: Int?) -> UsageWindow {
        UsageWindow(label: label, usedPercent: used, resetsAt: resets.map(now.addingTimeInterval), durationSeconds: length)
    }
    private func fiveHour(_ used: Double, resets: TimeInterval?) -> UsageWindow { window("5-hour", used, resets: resets, length: 18000) }
    private func weekly(_ used: Double, resets: TimeInterval?) -> UsageWindow { window("Weekly", used, resets: resets, length: 604800) }
    private func line(_ windows: UsageWindow...) -> PaceLine? {
        AiFormat.pace(.ok(windows: windows, plan: "Max", asOf: now, banked: nil), now: now)
    }

    // MARK: The spec's Examples table, in its order

    func testAWindowFillsBeforeItsReset() {
        XCTAssertEqual(line(fiveHour(60, resets: 3 * hour)), PaceLine(text: "5-hour: full in 1h 20m at this pace", short: "5-hour: full in 1h 20m"))
    }

    func testAWindowLastsUntilItsReset() {
        XCTAssertEqual(line(fiveHour(30, resets: hour)), PaceLine(text: "Lasts until the reset at this pace", short: nil))
    }

    func testOnlyTheWindowWithAForecastIsNamed() {
        XCTAssertEqual(line(fiveHour(5, resets: 4 * hour + 45 * minute), weekly(20, resets: 3 * day + 12 * hour)),
                       PaceLine(text: "Weekly: lasts until the reset at this pace", short: nil))
    }

    func testAWindowFullExactlyAtItsResetLasts() {
        XCTAssertEqual(line(fiveHour(50, resets: 2 * hour + 30 * minute), weekly(90, resets: day)),
                       PaceLine(text: "Weekly: full in 16h 0m at this pace", short: "Weekly: full in 16h 0m"))
        XCTAssertEqual(fiveHour(50, resets: 2 * hour + 30 * minute).pace(now: now), .lasts)
    }

    func testTheWindowThatIsFullFirstIsNamed() {
        XCTAssertEqual(line(fiveHour(80, resets: 2 * hour + 30 * minute), weekly(90, resets: day)),
                       PaceLine(text: "5-hour: full in 37m at this pace", short: "5-hour: full in 37m"))
    }

    func testAFullWindowHasNoLine() {
        XCTAssertNil(line(fiveHour(100, resets: hour)))
    }

    func testAnUnusedWindowLasts() {
        XCTAssertEqual(line(fiveHour(0, resets: 2 * hour)), PaceLine(text: "Lasts until the reset at this pace", short: nil))
    }

    func testTheFirstTenthOfAWindowHasNoLine() {
        XCTAssertNil(line(fiveHour(40, resets: 4 * hour + 40 * minute)))
        // A tenth of five hours is half an hour.
        XCTAssertEqual(fiveHour(40, resets: 4 * hour + 30 * minute).pace(now: now), .fills(in: 45 * minute))
        XCTAssertNil(fiveHour(40, resets: 4 * hour + 30 * minute + 1).pace(now: now))
    }

    func testAWindowOfUnknownLengthHasNoLine() {
        XCTAssertNil(line(window("Limit", 70, resets: hour, length: nil)))
        XCTAssertNil(line(window("Limit", 70, resets: hour, length: 0)))
    }

    // MARK: The rest of the contract

    func testTheExactReadingCountsNotTheRoundedOne() {
        let almostFull = fiveHour(99.6, resets: hour)
        XCTAssertEqual(almostFull.usedText, "100%")
        XCTAssertEqual(line(almostFull)?.text, "5-hour: full in under a minute at this pace")
        let barelyUsed = fiveHour(0.4, resets: hour)
        XCTAssertEqual(barelyUsed.usedText, "0%")
        XCTAssertEqual(barelyUsed.pace(now: now), .lasts)
    }

    func testOfTwoWindowsFullAtTheSameMomentTheOneShownFirstIsNamed() {
        let one = window("Weekly Opus", 90, resets: day, length: 604800), other = window("Weekly Sonnet", 90, resets: day, length: 604800)
        XCTAssertEqual(line(one, other)?.short, "Weekly Opus: full in 16h 0m")
        XCTAssertEqual(line(other, one)?.short, "Weekly Sonnet: full in 16h 0m")
    }

    func testAResetFurtherAwayThanTheWindowIsLongHasNoForecast() {
        XCTAssertNil(line(fiveHour(40, resets: 6 * hour)))
        XCTAssertNil(line(fiveHour(0, resets: 6 * hour)))
    }

    func testAResetThatIsUnknownOrPastHasNoForecast() {
        for resets in [nil, 0, -hour] as [TimeInterval?] { XCTAssertNil(line(fiveHour(60, resets: resets))) }
    }

    func testSeveralLastingWindowsAreNamedInTheOrderShown() {
        XCTAssertEqual(line(fiveHour(5, resets: 4 * hour + 45 * minute), weekly(20, resets: 3 * day), window("Weekly Opus", 10, resets: 3 * day, length: 604800))?.text,
                       "Weekly, Weekly Opus: lasts until the reset at this pace")
    }

    func testAnUnavailableOrPendingProviderHasNoLine() {
        XCTAssertNil(AiFormat.pace(.unavailable("Not signed in."), now: now))
        XCTAssertNil(AiFormat.pace(nil, now: now))
    }

    // MARK: The views

    private func all(_ view: NSView) -> [NSView] { [view] + view.subviews.flatMap(all) }

    private func demo() -> (AiModule, URL) {
        let diagnostics = Runtime.diagnostics
        Runtime.diagnostics = true // two providers with sample readings, and no requests
        defer { Runtime.diagnostics = diagnostics }
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent("qnotch-pace-\(UUID().uuidString)")
        let module = AiModule()
        module.initialize(ModuleContext(settings: SettingsStore(directory: directory), registries: ModuleRegistries(), shell: nil))
        return (module, directory)
    }

    /// Shows `result` on the Claude Code row and lays `view` out in a window that never shows.
    private func show(_ result: UsageResult?, in module: AiModule, _ view: NSView & AiDisplay, size: NSSize) -> NSWindow {
        module.showAccount(module.accounts[0])
        module.claudeResults[module.accounts[1].path] = result
        module.showAccount(module.accounts[1])
        view.reload()
        let window = NSWindow(contentRect: NSRect(origin: .zero, size: size), styleMask: .borderless, backing: .buffered, defer: true)
        window.isReleasedWhenClosed = false
        view.frame = NSRect(origin: .zero, size: size)
        window.contentView?.addSubview(view)
        window.contentView?.layoutSubtreeIfNeeded()
        return window
    }

    private func reading(_ windows: [UsageWindow], banked: BankedResets? = nil) -> UsageResult {
        .ok(windows: windows, plan: "Max", asOf: Date(), banked: banked)
    }
    /// A window that resets this long from the moment the views read the clock.
    private func live(_ label: String, _ used: Double, resets: TimeInterval, length: Int) -> UsageWindow {
        UsageWindow(label: label, usedPercent: used, resetsAt: Date().addingTimeInterval(resets), durationSeconds: length)
    }

    func testTheProviderCardPutsTheLineBetweenTheLastBarAndTheBankedResets() throws {
        let (module, directory) = demo()
        defer { module.stop(); try? FileManager.default.removeItem(at: directory) }
        let banked = BankedResets(count: 2, expiresAt: nil, label: nil)
        for (used, start, color) in [(90.0, "Weekly: full in ", NSColor.systemOrange), (20, "Lasts until the reset at this pace", Palette.textTertiary)] {
            let tab = AiTabView(module: module)
            let window = show(reading([live("5-hour", 10, resets: hour, length: 18000), live("Weekly", used, resets: day, length: 604800)], banked: banked),
                              in: module, tab, size: NSSize(width: 664, height: 308))
            defer { window.close() }
            let card = try XCTUnwrap(all(tab).first { $0.accessibilityRole() == .group && $0.accessibilityLabel() == "Claude Code" })
            let fields = all(card).compactMap { $0 as? NSTextField }
            let pace = try XCTUnwrap(fields.first { $0.stringValue.hasPrefix(start) }, start)
            let resets = try XCTUnwrap(fields.first { $0.stringValue == "2 banked resets" })
            XCTAssertEqual(pace.textColor, color)
            XCTAssertEqual(pace.font, resets.font)
            XCTAssertEqual(fields.filter { $0.stringValue.hasSuffix("at this pace") }.count, 1)
            // Window coordinates grow upwards.
            func place(_ view: NSView) -> NSRect { view.convert(view.bounds, to: nil) }
            let bars = all(card).filter { $0 is UsageBar }.map(place)
            XCTAssertEqual(bars.count, 2)
            XCTAssertLessThanOrEqual(place(pace).maxY, try XCTUnwrap(bars.map(\.minY).min()))
            XCTAssertLessThanOrEqual(place(resets).maxY, place(pace).minY)
        }
    }

    func testTheProviderCardKeepsNoRoomWithoutAForecast() throws {
        let (module, directory) = demo()
        defer { module.stop(); try? FileManager.default.removeItem(at: directory) }
        func height(_ length: Int?) throws -> CGFloat {
            let tab = AiTabView(module: module)
            let window = show(reading([UsageWindow(label: "5-hour", usedPercent: 20, resetsAt: Date().addingTimeInterval(hour), durationSeconds: length)]),
                              in: module, tab, size: NSSize(width: 664, height: 308))
            defer { window.close() }
            let card = try XCTUnwrap(all(tab).first { $0.accessibilityRole() == .group && $0.accessibilityLabel() == "Claude Code" })
            XCTAssertEqual(all(card).contains { ($0 as? NSTextField)?.stringValue.hasSuffix("at this pace") == true }, length != nil)
            return card.frame.height
        }
        XCTAssertGreaterThan(try height(18000), try height(nil) + 10)
    }

    /// A line longer than its card ends with an ellipsis: it neither wraps nor widens the card.
    func testALongLineStaysOnOneLineInItsCard() throws {
        let (module, directory) = demo()
        defer { module.stop(); try? FileManager.default.removeItem(at: directory) }
        let names = ["Weekly", "Weekly Opus", "Weekly Sonnet"]
        let tab = AiTabView(module: module)
        let window = show(reading([live("5-hour", 5, resets: 4.9 * hour, length: 18000)] + names.map { live($0, 10, resets: day, length: 604800) }),
                          in: module, tab, size: NSSize(width: 664, height: 308))
        defer { window.close() }
        let cards = ["Claude Code", "Codex"].compactMap { name in all(tab).first { $0.accessibilityRole() == .group && $0.accessibilityLabel() == name } }
        XCTAssertEqual(cards.map(\.frame.width), [327, 327])
        let pace = try XCTUnwrap(all(cards[0]).compactMap { $0 as? NSTextField }.first { $0.stringValue == "Weekly, Weekly Opus, Weekly Sonnet: lasts until the reset at this pace" })
        XCTAssertEqual(pace.lineBreakMode, .byTruncatingTail)
        XCTAssertGreaterThan(pace.intrinsicContentSize.width, pace.frame.width, "the line is not too long in this case")
        XCTAssertLessThan(pace.frame.height, 20)
    }

    func testTheUsageCardShowsOnlyAWindowThatFills() throws {
        let (module, directory) = demo()
        defer { module.stop(); try? FileManager.default.removeItem(at: directory) }
        func second(_ result: UsageResult?) -> (texts: [String], colors: [NSColor?]) {
            let card = AiUsageCardView(module: module)
            let window = show(result, in: module, card, size: NSSize(width: 190, height: 110))
            defer { window.close() }
            // The Claude Code row comes first: its figure, then its second line. Its name is the account picker, a button that
            // may hold a field of its own.
            let fields = all(card).compactMap { $0 as? NSTextField }.filter { !$0.isHiddenOrHasHiddenAncestor && !($0.superview is NSButton) }
            return (fields.map(\.stringValue), fields.map(\.textColor))
        }
        let fills = second(reading([live("5-hour", 60, resets: 3 * hour + 30, length: 18000), live("Weekly", 20, resets: day, length: 604800)]))
        XCTAssertEqual(fills.texts.prefix(2), ["60%", "5-hour: full in 1h 19m"])
        XCTAssertEqual(fills.colors[1], .systemOrange)
        let lasts = second(reading([live("5-hour", 30, resets: hour + 30, length: 18000), live("Weekly", 20, resets: day, length: 604800)]))
        XCTAssertEqual(lasts.texts.prefix(2), ["30%", "Weekly 20%  ·  resets in 1h 0m"])
        XCTAssertEqual(lasts.colors[1], Palette.textTertiary)
        for result in [.unavailable("Not signed in."), nil] as [UsageResult?] {
            XCTAssertFalse(second(result).texts.contains { $0.contains(": full ") })
        }
    }
}
