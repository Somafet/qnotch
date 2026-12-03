import XCTest
import QNotchMacCore

/// spec/battery-peeks.md, When peeks fire.
final class BatteryPeeksTests: XCTestCase {
    private func battery(_ percent: Int) -> PowerReading { PowerReading(percent: percent, external: false, charging: false) }
    private func plugged(_ percent: Int, charging: Bool = true) -> PowerReading { PowerReading(percent: percent, external: true, charging: charging) }

    /// The Windows sequence (tests/QNotch.WindowsTests/Program.cs, "Battery peeks"), step for step.
    func testWindowsSequence() {
        var rule = BatteryPeekTracker()
        func next(_ level: Int, _ external: Bool, charging: Bool = false, power: Bool = true, low: Bool = true, battery: Bool = true) -> BatteryPeek? {
            rule.observe(battery ? PowerReading(percent: level, external: external, charging: charging) : nil, power: power, low: low)
        }
        XCTAssertNil(next(15, false))                                                      // a starting point shows nothing; 20% counts as shown
        XCTAssertNil(next(12, false)); XCTAssertEqual(next(10, false), .low(10, threshold: 10)); XCTAssertNil(next(5, false))
        XCTAssertEqual(next(5, true, charging: true), .charging(5))
        XCTAssertNil(next(100, true))                                                      // charging alone changing shows nothing
        XCTAssertEqual(next(100, false), .onBattery(100))
        XCTAssertNil(next(21, false)); XCTAssertEqual(next(20, false), .low(20, threshold: 20)); XCTAssertNil(next(19, false))
        XCTAssertEqual(next(8, false), .low(8, threshold: 10))                             // a jump past both thresholds warns once
        XCTAssertNil(next(8, true)); XCTAssertTrue(rule.pending)                           // not charging yet below 95%: wait one reading
        XCTAssertEqual(next(8, true), .pluggedIn(8)); XCTAssertFalse(rule.pending)         // still not charging: Plugged in
        XCTAssertEqual(next(8, false), .onBattery(8))
        XCTAssertNil(next(8, true)); XCTAssertEqual(next(8, true, charging: true), .charging(8))  // the charging bit came late
        XCTAssertEqual(next(9, false), .onBattery(9))
        XCTAssertNil(next(9, true)); XCTAssertNil(next(9, false)); XCTAssertFalse(rule.pending)  // a brief contact shows nothing
        XCTAssertEqual(next(9, true, charging: true), .charging(9))
        XCTAssertEqual(next(100, false), .onBattery(100)); XCTAssertEqual(next(98, true), .pluggedIn(98))  // full: no wait
        rule.reset()
        XCTAssertNil(next(50, true)); XCTAssertEqual(next(50, false), .onBattery(50))
        XCTAssertEqual(next(18, false), .low(18, threshold: 20))
        XCTAssertNil(next(18, true, power: false)); XCTAssertNil(next(18, false, power: false))  // the switch only hides the peek
        XCTAssertNil(next(15, false, low: false)); XCTAssertNil(next(9, false, low: false)); XCTAssertNil(next(5, false))
        XCTAssertNil(next(50, false, battery: false)); XCTAssertNil(next(50, true))        // no battery: the next reading starts over
    }

    func testUnpluggingAtFifteenWarnsAtTenNotTwenty() {
        var rule = BatteryPeekTracker()
        _ = rule.observe(PowerReading(percent: 15, external: true, charging: false), power: true, low: true)
        XCTAssertEqual(rule.observe(PowerReading(percent: 15, external: false, charging: false), power: true, low: true), .onBattery(15))
        XCTAssertNil(rule.observe(PowerReading(percent: 14, external: false, charging: false), power: true, low: true))
        XCTAssertEqual(rule.observe(PowerReading(percent: 10, external: false, charging: false), power: true, low: true), .low(10, threshold: 10))
    }

    func testResetDuringAPendingPlugIn() {
        var rule = BatteryPeekTracker()
        _ = rule.observe(PowerReading(percent: 50, external: false, charging: false), power: true, low: true)
        XCTAssertNil(rule.observe(PowerReading(percent: 50, external: true, charging: false), power: true, low: true))
        XCTAssertTrue(rule.pending)
        rule.reset()   // a wake or a switch turned on
        XCTAssertFalse(rule.pending)
        XCTAssertNil(rule.observe(PowerReading(percent: 50, external: true, charging: true), power: true, low: true), "After a reset the reading is a starting point")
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
