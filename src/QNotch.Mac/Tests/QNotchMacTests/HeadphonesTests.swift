import XCTest
@testable import QNotchMacCore
@testable import QNotchMac

/// spec/headphones.md: the broadcast parser against every shared fixture case, which broadcast is ours,
/// stale levels, peeks, text, settings and setup codes.
final class HeadphonesTests: XCTestCase {
    private var root: URL {
        URL(fileURLWithPath: #filePath).deletingLastPathComponent().deletingLastPathComponent()
            .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
    }

    private func cases() throws -> [[String: Any]] {
        let url = root.appendingPathComponent("tests/fixtures/headphones/proximity-pairing.json")
        let json = try XCTUnwrap(JSONSerialization.jsonObject(with: Data(contentsOf: url)) as? [String: Any])
        return try XCTUnwrap(json["cases"] as? [[String: Any]])
    }

    func testParserMatchesEverySharedFixture() throws {
        let all = try cases()
        XCTAssertFalse(all.isEmpty)
        for item in all {
            let name = try XCTUnwrap(item["name"] as? String)
            let payload = try XCTUnwrap(ProximityPairing.hexBytes(try XCTUnwrap(item["payload"] as? String)), name)
            let valid = try XCTUnwrap(item["valid"] as? Bool)
            let parsed = ProximityPairing.parse(payload)
            // The CoreBluetooth form carries the company id first, and passes the cheap first check only when valid.
            let manufacturer = Data([0x4C, 0x00] + payload)
            XCTAssertEqual(ProximityPairing.parse(manufacturerData: manufacturer), parsed, name)
            guard valid else {
                XCTAssertNil(parsed, name)
                continue
            }
            XCTAssertTrue(ProximityPairing.isCandidate(manufacturer), name)
            let broadcast = try XCTUnwrap(parsed, name)
            let expected = try XCTUnwrap(item["expected"] as? [String: Any], name)
            XCTAssertEqual(String(format: "0x%04X", broadcast.modelId), expected["modelId"] as? String, name)
            XCTAssertEqual(broadcast.senderIsLeft ? "left" : "right", expected["sender"] as? String, name)
            for (side, pod) in [("left", broadcast.left), ("right", broadcast.right)] {
                let want = try XCTUnwrap(expected[side] as? [String: Any], name)
                XCTAssertEqual(pod.level, want["level"] as? Int, "\(name) \(side) level")
                XCTAssertEqual(pod.charging, want["charging"] as? Bool, "\(name) \(side) charging")
                XCTAssertEqual(pod.inEar, want["inEar"] as? Bool, "\(name) \(side) in ear")
            }
            let box = try XCTUnwrap(expected["case"] as? [String: Any], name)
            XCTAssertEqual(broadcast.case.percent, box["level"] as? Int, "\(name) case level")
            XCTAssertEqual(broadcast.case.charging, box["charging"] as? Bool, "\(name) case charging")
            XCTAssertEqual(broadcast.bothInCase, expected["bothInCase"] as? Bool, name)
            XCTAssertEqual(broadcast.lidOpen, expected["lidOpen"] as? Bool, name)
        }
    }

    func testCandidateCheckRejectsOtherAppleMessages() {
        XCTAssertFalse(ProximityPairing.isCandidate(Data([0x4C, 0x00, 0x10, 0x05, 0x01])))
        XCTAssertFalse(ProximityPairing.isCandidate(Data(repeating: 0, count: 29)))
        XCTAssertFalse(ProximityPairing.isCandidate(Data([0x06, 0x00, 0x07, 0x19] + [UInt8](repeating: 0, count: 25))))
    }

    func testKindNeedsAppleVendorAndKnownModel() {
        XCTAssertTrue(ProximityPairing.isAirPods(vendor: 0x004C, product: 0x2014))
        XCTAssertTrue(ProximityPairing.isAirPods(vendor: 0x004C, product: 0x2012))
        XCTAssertFalse(ProximityPairing.isAirPods(vendor: 0x004C, product: 0x0267))
        XCTAssertFalse(ProximityPairing.isAirPods(vendor: 0x054C, product: 0x2014))
        XCTAssertFalse(ProximityPairing.isAirPods(vendor: nil, product: 0x2014))
    }

    // MARK: State

    private let start = Date(timeIntervalSince1970: 1_000_000)
    private func broadcast(_ name: String) throws -> Broadcast {
        let item = try XCTUnwrap(try cases().first { $0["name"] as? String == name })
        return try XCTUnwrap(ProximityPairing.parse(try XCTUnwrap(ProximityPairing.hexBytes(item["payload"] as! String))))
    }
    private func airPods(connected: Bool = false) -> DeviceReading {
        DeviceReading(id: "a", name: "AirPods Pro", connected: connected, vendorId: 0x004C, productId: 0x2014)
    }

    func testConnectAndDisconnectWithoutStaleLevels() {
        var state = HeadphonesState()
        XCTAssertEqual(state.apply([DeviceReading(id: "s", name: "WH-1000XM5", connected: false)], now: start), [])
        XCTAssertEqual(state.apply([DeviceReading(id: "s", name: "WH-1000XM5", connected: true, single: 80)], now: start), [.connected("s")])
        XCTAssertEqual(state.headset("s")?.battery.percent, 80)
        XCTAssertEqual(state.headset("s")?.kind, .generic)
        _ = state.apply([DeviceReading(id: "s", name: "WH-1000XM5", connected: false, single: 80)], now: start)
        XCTAssertNil(state.headset("s")?.battery.percent, "a disconnected headset keeps no level, whatever the OS returns")
        XCTAssertEqual(state.apply([DeviceReading(id: "s", name: "WH-1000XM5", connected: true)], now: start), [.connected("s")])
        XCTAssertNil(state.headset("s")?.battery.percent, "unknown stays unknown, never 0")
    }

    func testBroadcastMatchesOnlyAPairedModelAboveTheThreshold() throws {
        var state = HeadphonesState()
        _ = state.apply([airPods()], now: start)
        XCTAssertEqual(state.headset("a")?.kind, .airpods)
        let open = try broadcast("case-open-left-sends")
        XCTAssertEqual(state.apply(open, rssi: -71, sender: "ours", now: start), [], "below -70 dBm")
        XCTAssertEqual(state.apply(open, rssi: -127, sender: "ours", now: start, threshold: -200), [], "no reading never passes")
        var other = open
        other.modelId = 0x200E
        XCTAssertEqual(state.apply(other, rssi: -40, sender: "ours", now: start), [], "a model that is not paired")
        let events = state.apply(open, rssi: -70, sender: "ours", now: start)
        XCTAssertEqual(events.first, .lidOpened("a"))
        XCTAssertEqual(state.headset("a")?.left, Level(percent: 80, charging: true))
        XCTAssertEqual(state.headset("a")?.case, Level(percent: 40, charging: false))
        XCTAssertEqual(state.headset("a")?.battery.percent, 70, "the lower pod; the case never counts")
        XCTAssertTrue(state.headset("a")!.showsLevels(now: start.addingTimeInterval(119)))
        XCTAssertFalse(state.headset("a")!.showsLevels(now: start.addingTimeInterval(121)))
        XCTAssertTrue(state.expire(now: start.addingTimeInterval(121)))
        XCTAssertNil(state.headset("a")?.left.percent)
    }

    func testStrongestSenderWinsWithinTenSeconds() throws {
        var state = HeadphonesState()
        _ = state.apply([airPods()], now: start)
        let open = try broadcast("case-open-left-sends")        // ours: L 80, R 70, case 40, in the case, lid open
        var closed = try broadcast("lid-closed-all-charging")    // ours later: all 100/100/50, in the case, lid closed
        closed.modelId = 0x2014
        let stranger = try broadcast("in-ears-right-sends")     // a stranger's pair: L 60, R 90, in ears
        func at(_ seconds: TimeInterval) -> Date { start.addingTimeInterval(seconds) }

        XCTAssertEqual(state.apply(open, rssi: -50, sender: "ours", now: at(0)).first, .lidOpened("a"))
        // A weaker sender of the same model is ignored within the window, whatever it says.
        XCTAssertEqual(state.apply(stranger, rssi: -60, sender: "stranger", now: at(2)), [])
        XCTAssertEqual(state.apply(stranger, rssi: -51, sender: "stranger", now: at(9)), [])
        XCTAssertEqual(state.headset("a")?.left.percent, 80)
        // Our sender keeps winning with its strongest signal in the window, so a dip still brings its newer state.
        XCTAssertEqual(state.apply(closed, rssi: -58, sender: "ours", now: at(9.5)).last, .lidClosed("a"))
        XCTAssertEqual(state.headset("a")?.left.percent, 100)
        // A stronger sender wins at once; out of the case its lid bit means nothing.
        XCTAssertFalse(state.apply(stranger, rssi: -45, sender: "stranger", now: at(10)).isEmpty)
        XCTAssertEqual(state.headset("a")?.left.percent, 60)
        XCTAssertNil(state.headset("a")?.lidOpen)
        // Signals older than 10 s drop out: at 19 the stranger's -45 (from 10) still counts; at 20.5 it is gone,
        // and ours (-50 at 0 and -58 at 9.5 gone too) wins with -65.
        XCTAssertEqual(state.apply(open, rssi: -65, sender: "ours", now: at(19)), [])
        XCTAssertEqual(state.apply(open, rssi: -65, sender: "ours", now: at(20.5)).first, .lidOpened("a"))
        XCTAssertEqual(state.headset("a")?.left.percent, 80)
        // Below the threshold never counts, so it never outranks anything.
        XCTAssertEqual(state.apply(stranger, rssi: -71, sender: "stranger", now: at(21)), [])
        XCTAssertEqual(state.headset("a")?.left.percent, 80)
    }

    func testLidMeansNothingOutOfTheCase() throws {
        var state = HeadphonesState()
        _ = state.apply([airPods()], now: start)
        // In ears with the closed bit clear: reads open, but no pod is in the case.
        var inEars = try broadcast("in-ears-right-sends")
        XCTAssertTrue(ProximityPairing.parse([0x07, 0x19, 0x01, 0x14, 0x20, 0x0a, 0x69, 0x0f, 0x00] + [UInt8](repeating: 0, count: 18))!.lidOpen)
        inEars.lidOpen = true
        XCTAssertFalse(state.apply(inEars, rssi: -50, sender: "ours", now: start).contains(.lidOpened("a")))
        XCTAssertNil(state.headset("a")?.lidOpen)
        // A charging pod is in the case: the bit counts.
        XCTAssertEqual(state.apply(try broadcast("charging-pod-not-in-ear"), rssi: -50, sender: "ours", now: start).first, .lidOpened("a"))
    }

    func testExactLevelsWinWhileConnected() throws {
        var state = HeadphonesState()
        var reading = airPods(connected: true)
        reading.left = 83; reading.right = 77; reading.case = 0
        _ = state.apply([reading], now: start)
        XCTAssertEqual(state.headset("a")?.case.percent, nil, "0 for the case means unknown")
        _ = state.apply(try broadcast("case-open-left-sends"), rssi: -50, sender: "ours", now: start)
        XCTAssertEqual(state.headset("a")?.left.percent, 83)
        XCTAssertEqual(state.headset("a")?.right.percent, 77)
        XCTAssertEqual(state.headset("a")?.case.percent, 40, "the broadcast fills a part the OS does not know")
        XCTAssertEqual(state.headset("a")?.left.charging, true)
    }

    func testLowBatteryOncePerThresholdPerConnectionNotWhileCharging() {
        var state = HeadphonesState()
        func read(_ level: Int?, connected: Bool = true) -> [HeadphonesState.Event] {
            state.apply([DeviceReading(id: "s", name: "Buds", connected: connected, single: level)], now: start)
        }
        XCTAssertEqual(read(25), [.connected("s")])
        XCTAssertEqual(read(19), [.levels("s"), .lowBattery("s", 20)])
        XCTAssertEqual(read(18), [.levels("s")])
        XCTAssertEqual(read(9), [.levels("s"), .lowBattery("s", 10)])
        XCTAssertEqual(read(8), [.levels("s")])
        _ = read(nil, connected: false)
        XCTAssertEqual(read(5), [.connected("s"), .lowBattery("s", 10)], "a new connection warns again, once, at the lowest threshold")

        var pods = HeadphonesState()
        var reading = airPods(connected: true)
        reading.left = 50; reading.right = 50
        _ = pods.apply([reading], now: start)
        // The broadcast says the low pod charges: no warning.
        var low = try! broadcast("lid-closed-all-charging")
        low.modelId = 0x2014
        reading.left = 8
        XCTAssertFalse(pods.apply(low, rssi: -50, sender: "ours", now: start).contains(.lowBattery("a", 10)))
        XCTAssertFalse(pods.apply([reading], now: start).contains(.lowBattery("a", 10)))
    }

    func testOnePeekPerHeadsetWithinTenSeconds() {
        var plan = HeadphonesPeekPlan()
        let on = HeadphonesSettings()
        XCTAssertEqual(plan.decide(.lidOpened("a"), settings: on, isShowing: { _ in false }, now: start), .show(.caseOpen))
        XCTAssertEqual(plan.decide(.connected("a"), settings: on, isShowing: { _ in true }, now: start.addingTimeInterval(3)), .update)
        XCTAssertEqual(plan.decide(.levels("a"), settings: on, isShowing: { _ in true }, now: start.addingTimeInterval(4)), .update)
        XCTAssertEqual(plan.decide(.connected("b"), settings: on, isShowing: { _ in false }, now: start.addingTimeInterval(4)), .show(.connected))
        XCTAssertEqual(plan.decide(.connected("a"), settings: on, isShowing: { _ in false }, now: start.addingTimeInterval(11)), .show(.connected))
        var off = HeadphonesSettings()
        off.showConnected = false; off.showCase = false; off.lowBattery = false
        var quiet = HeadphonesPeekPlan()
        XCTAssertEqual(quiet.decide(.connected("a"), settings: off, isShowing: { _ in false }, now: start), .nothing)
        XCTAssertEqual(quiet.decide(.lidOpened("a"), settings: off, isShowing: { _ in false }, now: start), .nothing)
        XCTAssertEqual(quiet.decide(.lowBattery("a", 20), settings: off, isShowing: { _ in false }, now: start), .nothing)
        XCTAssertEqual(quiet.decide(.lidClosed("a"), settings: on, isShowing: { _ in true }, now: start), .nothing)
    }

    func testText() {
        var generic = Headset(id: "s", name: "WH-1000XM5", connected: true, kind: .generic)
        XCTAssertEqual(HeadphonesText.peek(.connected, generic), "Connected")
        generic.single = Level(percent: 80)
        XCTAssertEqual(HeadphonesText.peek(.connected, generic), "80%")
        XCTAssertEqual(HeadphonesText.peek(.lowBattery(10), generic), "Battery low · 80%")
        var pods = Headset(id: "a", name: "AirPods Pro", connected: true, kind: .airpods, productId: 0x2014)
        XCTAssertEqual(HeadphonesText.peek(.caseOpen, pods), "", "every part unknown: just the name")
        XCTAssertEqual(HeadphonesText.peek(.connected, pods), "Connected", "before its first broadcast, the generic text")
        pods.left = Level(percent: 80); pods.case = Level(percent: 40, charging: true)
        XCTAssertEqual(HeadphonesText.peek(.caseOpen, pods), "L 80% · Case \(HeadphonesText.charging)40%")
        XCTAssertEqual(HeadphonesText.peek(.connected, pods), "L 80% · Case \(HeadphonesText.charging)40%", "a connected AirPods shows the case-open line")
        XCTAssertEqual(HeadphonesText.parts(pods, omitUnknown: false), "L 80% · R -- · Case \(HeadphonesText.charging)40%")
        pods.inEarLeft = true
        XCTAssertEqual(HeadphonesText.partList(pods, omitUnknown: false).map(\.inEar), [true, false, false])
    }

    func testRowsPutConnectedFirstThenMostRecent() {
        var a = Headset(id: "a", name: "A", connected: false, kind: .generic); a.lastConnected = start
        var b = Headset(id: "b", name: "B", connected: false, kind: .generic); b.lastConnected = start.addingTimeInterval(5)
        let c = Headset(id: "c", name: "C", connected: true, kind: .generic)
        let d = Headset(id: "d", name: "D", connected: false, kind: .generic)
        XCTAssertEqual(Headphones.rows([a, b, c, d]).map(\.id), ["c", "b", "a"])
    }

    // MARK: Settings

    func testSettingsDefaultsAndCamelCaseFile() throws {
        XCTAssertEqual(try JSONDecoder().decode(HeadphonesSettings.self, from: Data("{}".utf8)), HeadphonesSettings())
        let saved = try JSONDecoder().decode(HeadphonesSettings.self, from: Data(#"{"showConnected":false,"showCase":false,"lowBattery":true}"#.utf8))
        XCTAssertFalse(saved.showConnected); XCTAssertFalse(saved.showCase); XCTAssertTrue(saved.lowBattery)
        let keys = try XCTUnwrap(JSONSerialization.jsonObject(with: JSONEncoder().encode(HeadphonesSettings())) as? [String: Bool])
        XCTAssertEqual(Set(keys.keys), ["showConnected", "showCase", "lowBattery"])
    }

    func testOffByDefaultInTheTourAfterVolume() {
        let general = GeneralSettings()
        XCTAssertFalse(general.isEnabled("headphones"))
        let glance = Onboarding.groups[0].modules
        XCTAssertEqual(glance.firstIndex(of: "headphones"), glance.firstIndex(of: "volume").map { $0 + 1 })
        XCTAssertTrue(ModuleList.all.contains { $0.id == "headphones" && $0.tourNote == "Asks for Bluetooth access." && $0.turnedOn != nil })
    }

    func testSetupCodeCarriesTheSwitches() throws {
        var snapshot = SetupCode.Snapshot(general: GeneralSettings(), gameMode: GameModeSettings(), timer: TimerSettings(), weather: WeatherSettings(),
                                          notifications: NotificationSettings(), ai: AiSettings(), agents: AgentsSettings())
        snapshot.headphones.showCase = false
        snapshot.headphones.lowBattery = false
        snapshot.general.setEnabled("headphones", true)
        let code = SetupCode.export(snapshot)
        let plan = try SetupCode.read(code, current: SetupCode.Snapshot(general: GeneralSettings(), gameMode: GameModeSettings(), timer: TimerSettings(),
                                                                       weather: WeatherSettings(), notifications: NotificationSettings(), ai: AiSettings(),
                                                                       agents: AgentsSettings()), modules: ["headphones"])
        XCTAssertEqual(plan.result.headphones, snapshot.headphones)
        XCTAssertEqual(plan.turnsOn, ["headphones"])
    }

    func testSystemProfilerFallback() throws {
        let json = #"""
        {"SPBluetoothDataType":[{"device_connected":[{"WH-1000XM5":{"device_address":"AA:BB:CC:DD:EE:FF","device_vendorID":"0x054C","device_productID":"0x0DF0","device_batteryLevelMain":"80%","device_minorType":"Headset"}}],
          "device_not_connected":[{"AirPods Pro":{"device_address":"11:22:33:44:55:66","device_vendorID":"0x004C","device_productID":"0x200E","device_batteryLevelCase":"0%"}}]}]}
        """#
        let readings = try XCTUnwrap(BluetoothHeadsets.parseProfiler(Data(json.utf8)))
        XCTAssertEqual(readings, [
            DeviceReading(id: "aa-bb-cc-dd-ee-ff", name: "WH-1000XM5", connected: true, vendorId: 0x054C, productId: 0x0DF0, single: 80),
            DeviceReading(id: "11-22-33-44-55-66", name: "AirPods Pro", connected: false, vendorId: 0x004C, productId: 0x200E)
        ])
    }
}
