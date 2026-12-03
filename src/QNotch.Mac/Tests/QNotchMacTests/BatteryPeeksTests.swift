import XCTest
import QNotchMacCore

/// spec/battery-peeks.md, When peeks fire.
final class BatteryPeeksTests: XCTestCase {
    private func battery(_ percent: Int) -> PowerReading { PowerReading(percent: percent, external: false, charging: false) }
    private func plugged(_ percent: Int, charging: Bool = true) -> PowerReading { PowerReading(percent: percent, external: true, charging: charging) }

    func testStartingPointShowsNothing() {
        var tracker = BatteryPeekTracker()
        XCTAssertNil(tracker.observe(battery(80), power: true, low: true))
        XCTAssertNil(tracker.observe(battery(80), power: true, low: true))
        var fresh = BatteryPeekTracker()
        XCTAssertNil(fresh.observe(plugged(80), power: true, low: true), "A cable already in at the start does not peek")
    }

    func testPowerSourceChanges() {
        var tracker = BatteryPeekTracker()
        _ = tracker.observe(battery(80), power: true, low: true)
        XCTAssertEqual(tracker.observe(plugged(80), power: true, low: true), .charging(80))
        XCTAssertNil(tracker.observe(plugged(100, charging: false), power: true, low: true), "Charging alone changing shows nothing")
        XCTAssertEqual(tracker.observe(battery(100), power: true, low: true), .onBattery(100))
        XCTAssertEqual(tracker.observe(plugged(100, charging: false), power: true, low: true), .pluggedIn(100))
        XCTAssertNil(tracker.observe(plugged(100, charging: true), power: true, low: true))
    }

    func testChargingThatStartsJustAfterPluggingInBecomesCharging() {
        var tracker = BatteryPeekTracker()
        _ = tracker.observe(battery(50), power: true, low: true, now: 100)
        XCTAssertEqual(tracker.observe(plugged(50, charging: false), power: true, low: true, now: 200), .pluggedIn(50))
        XCTAssertEqual(tracker.observe(plugged(50, charging: true), power: true, low: true, now: 201.5), .charging(50))
        XCTAssertNil(tracker.observe(plugged(51, charging: true), power: true, low: true, now: 202))
        // Later than the window, or a second time, it is a change in charging alone.
        XCTAssertNil(tracker.observe(plugged(100, charging: false), power: true, low: true, now: 300))
        XCTAssertNil(tracker.observe(plugged(99, charging: true), power: true, low: true, now: 301))
        _ = tracker.observe(battery(99), power: true, low: true, now: 400)
        XCTAssertEqual(tracker.observe(plugged(99, charging: false), power: true, low: true, now: 500), .pluggedIn(99))
        XCTAssertNil(tracker.observe(plugged(99, charging: true), power: true, low: true, now: 504))
    }

    func testLowThresholdsFireOncePerTimeOnBattery() {
        var tracker = BatteryPeekTracker()
        _ = tracker.observe(battery(30), power: true, low: true)
        XCTAssertNil(tracker.observe(battery(21), power: true, low: true))
        XCTAssertEqual(tracker.observe(battery(20), power: true, low: true), .low(20, threshold: 20))
        XCTAssertNil(tracker.observe(battery(19), power: true, low: true))
        XCTAssertNil(tracker.observe(battery(15), power: true, low: true))
        XCTAssertEqual(tracker.observe(battery(10), power: true, low: true), .low(10, threshold: 10))
        XCTAssertNil(tracker.observe(battery(9), power: true, low: true))
        // Plugging in re-arms both.
        XCTAssertEqual(tracker.observe(plugged(9), power: true, low: true), .charging(9))
        XCTAssertNil(tracker.observe(plugged(25, charging: true), power: true, low: true), "No warning on external power")
        XCTAssertEqual(tracker.observe(battery(25), power: true, low: true), .onBattery(25))
        XCTAssertEqual(tracker.observe(battery(20), power: true, low: true), .low(20, threshold: 20))
    }

    func testThresholdsAlreadyReachedCountAsShown() {
        var tracker = BatteryPeekTracker()
        _ = tracker.observe(plugged(15), power: true, low: true)
        XCTAssertEqual(tracker.observe(battery(15), power: true, low: true), .onBattery(15))
        XCTAssertNil(tracker.observe(battery(14), power: true, low: true), "Unplugging at 15% does not warn at 20%")
        XCTAssertEqual(tracker.observe(battery(10), power: true, low: true), .low(10, threshold: 10))

        var start = BatteryPeekTracker()
        XCTAssertNil(start.observe(battery(18), power: true, low: true))
        XCTAssertNil(start.observe(battery(17), power: true, low: true), "A starting point at 18% counts 20% as shown")
        XCTAssertEqual(start.observe(battery(10), power: true, low: true), .low(10, threshold: 10))
    }

    func testDropPastBothThresholdsWarnsOnceAtTheLower() {
        var tracker = BatteryPeekTracker()
        _ = tracker.observe(battery(25), power: true, low: true)
        XCTAssertEqual(tracker.observe(battery(8), power: true, low: true), .low(8, threshold: 10))
        XCTAssertNil(tracker.observe(battery(7), power: true, low: true))
    }

    func testSwitchesOffShowNothingButKeepTrack() {
        var tracker = BatteryPeekTracker()
        _ = tracker.observe(battery(80), power: false, low: false)
        XCTAssertNil(tracker.observe(plugged(80), power: false, low: true))
        XCTAssertNil(tracker.observe(battery(80), power: false, low: true))
        XCTAssertNil(tracker.observe(battery(20), power: true, low: false))
        XCTAssertNil(tracker.observe(battery(19), power: true, low: true), "A threshold crossed with the warning off is not shown later")
    }

    func testResetAndNoBattery() {
        var tracker = BatteryPeekTracker()
        _ = tracker.observe(battery(80), power: true, low: true)
        tracker.reset()
        XCTAssertNil(tracker.observe(plugged(80), power: true, low: true), "The first reading after a wake only sets the starting point")
        XCTAssertNil(tracker.observe(nil, power: true, low: true))
        XCTAssertNil(tracker.last)
        XCTAssertNil(tracker.observe(battery(80), power: true, low: true))
    }

    func testSettingsDefaultsAndOlderFiles() throws {
        XCTAssertTrue(StatsSettings().powerPeek)
        XCTAssertTrue(StatsSettings().lowBattery)
        let old = try JSONDecoder().decode(StatsSettings.self, from: Data(#"{"wingCPU":false}"#.utf8))
        XCTAssertTrue(old.powerPeek && old.lowBattery && !old.wingCPU)
        var settings = StatsSettings()
        settings.powerPeek = false
        let saved = try JSONDecoder().decode(StatsSettings.self, from: JSONEncoder().encode(settings))
        XCTAssertFalse(saved.powerPeek)
        XCTAssertTrue(saved.lowBattery)
        XCTAssertFalse(StatsSettings.with { $0.wingBattery = false; $0.powerPeek = false; $0.lowBattery = false }.watchesBattery)
        XCTAssertTrue(StatsSettings.with { $0.wingBattery = false; $0.powerPeek = false }.watchesBattery)
    }

    func testSetupCodeCarriesBothSwitches() throws {
        var stats = StatsSettings()
        stats.powerPeek = false
        stats.wingCPU = false
        let snapshot = SetupCode.Snapshot(general: GeneralSettings(), gameMode: GameModeSettings(), timer: TimerSettings(), weather: WeatherSettings(),
                                          notifications: NotificationSettings(), ai: AiSettings(), agents: AgentsSettings(), stats: stats)
        let code = SetupCode.export(snapshot)
        let plan = try SetupCode.read(code, current: SetupCode.Snapshot(general: GeneralSettings(), gameMode: GameModeSettings(), timer: TimerSettings(),
                                                                         weather: WeatherSettings(), notifications: NotificationSettings(), ai: AiSettings(),
                                                                         agents: AgentsSettings()), modules: [])
        XCTAssertFalse(plan.result.stats.powerPeek)
        XCTAssertTrue(plan.result.stats.lowBattery)
        XCTAssertTrue(plan.result.stats.wingCPU, "Wing choices are not part of codes")
        XCTAssertTrue(plan.titles.contains(L.t("stats.module.title")))
    }
}

private extension StatsSettings {
    static func with(_ change: (inout StatsSettings) -> Void) -> StatsSettings { var settings = StatsSettings(); change(&settings); return settings }
}
