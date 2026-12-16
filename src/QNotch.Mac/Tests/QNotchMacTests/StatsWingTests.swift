import AppKit
import XCTest
import QNotchMacCore
@testable import QNotchMac

/// The stats wings tell the shell to measure again when a value changes a segment's width, and
/// only redraw when it does not.
final class StatsWingTests: XCTestCase {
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

    /// A MacBook display with a camera housing (as in StatusGutterTests).
    private let layout = DisplayLayout(frame: CGRect(x: -100, y: 200, width: 1512, height: 982),
                                       visibleFrame: CGRect(x: -100, y: 200, width: 1512, height: 945),
                                       safeTop: 37, cameraGap: CGRect(x: 560, y: 1145, width: 192, height: 37))

    private func withModule(_ body: (StatsModule, Shell, ModuleRegistries) throws -> Void) throws {
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent("stats-wings-" + UUID().uuidString)
        let store = SettingsStore(directory: directory)
        // Network on the left and RAM on the right; no battery watch in the test.
        var settings = StatsSettings()
        settings.wingCPU = false
        settings.wingNetwork = true
        settings.powerPeek = false
        settings.lowBattery = false
        store.save("stats", settings)
        let shell = Shell(), registries = ModuleRegistries(), module = StatsModule()
        registries.owner = "stats"
        module.initialize(ModuleContext(settings: store, registries: registries, shell: shell))
        registries.owner = nil
        defer {
            module.stop()
            try? FileManager.default.removeItem(at: directory)
        }
        try body(module, shell, registries)
    }

    private func reading(down: Double, up: Double) -> StatsSample {
        StatsSample(cpu: 5, memoryUsed: 4, memoryTotal: 8, gpu: nil, download: down, upload: up)
    }

    func testRateThatChangesWidthMeasuresTheWingsAgain() throws {
        try withModule { module, shell, registries in
            let network = try XCTUnwrap(registries.segments.items.first { $0.id == "stats.network" }).makeView()
            let initial = shell.segmentChanges
            module.show(reading(down: 96_000, up: 88_000))
            XCTAssertFalse(network.isHidden)
            XCTAssertEqual(shell.segmentChanges - initial, 1, "the rate appearing measures the wings")
            // From the issue's example, through the 78-point minimum and back, then past a megabyte.
            let rates: [(Double, Double)] = [(95_000, 87_000), (100_000, 48_000), (100_000, 100_000), (999_000, 999_000),
                                             (1_000, 1_000), (2_000, 3_000), (5_400_000, 12_000_000), (96_000, 88_000)]
            var widened = false
            for (down, up) in rates {
                let before = network.fittingSize.width, changes = shell.segmentChanges
                module.show(reading(down: down, up: up))
                let after = network.fittingSize.width
                widened = widened || after > before
                XCTAssertEqual(shell.segmentChanges - changes, before == after ? 0 : 1,
                               "↓\(down) ↑\(up): width \(before) -> \(after)")
            }
            XCTAssertTrue(widened, "some rate is wider than the minimum, or the test checks nothing")
        }
    }

    /// The issue's case: the wing measured for a narrow rate has no room for a wider one, and the
    /// shell drops the cluster; measured again, the wider rate fits.
    func testWiderRateFitsTheWingMeasuredForIt() throws {
        try withModule { module, shell, registries in
            let strip = StatusStrip()
            strip.build(registries.segments, opacity: 1, activate: { _ in })
            module.show(reading(down: 1_000, up: 1_000))
            let narrow = strip.measure(layout, hidden: [], peeking: false)
            let changes = shell.segmentChanges
            module.show(reading(down: 100_000, up: 100_000))
            XCTAssertEqual(shell.segmentChanges, changes + 1)
            let stale = try XCTUnwrap(layout.wings(expanded: false, wing: narrow)).left
            XCTAssertNil(StatusGutters.frame(size: strip.leading.fittingSize, in: stale, side: .left),
                         "the old wing has no room for the wider rate")
            let wing = strip.measure(layout, hidden: [], peeking: false)
            XCTAssertGreaterThan(wing, narrow)
            let area = try XCTUnwrap(layout.wings(expanded: false, wing: wing)).left
            XCTAssertNotNil(StatusGutters.frame(size: strip.leading.fittingSize, in: area, side: .left))
        }
    }
}
