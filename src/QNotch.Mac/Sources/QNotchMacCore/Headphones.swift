import Foundation

// Headphones (spec/headphones.md): the AirPods proximity-pairing parser, the headset model, which
// broadcast is ours, when a peek shows, and the text. No Bluetooth here: the app target feeds it.

/// Apple's proximity-pairing broadcast, written from the spec's byte layout (not from any GPL decoder).
public enum ProximityPairing {
    public static let appleCompanyID: UInt16 = 0x004C
    public static let payloadLength = 27

    /// Model ids that make a paired Apple headset `airpods` (spec, Broadcast layout). Names are for tests and
    /// reading only: the name shown is always the OS device name.
    public static let models: [UInt16: String] = [
        0x2002: "AirPods", 0x200F: "AirPods (2nd generation)", 0x2013: "AirPods (3rd generation)", 0x2019: "AirPods 4",
        0x201B: "AirPods 4 with ANC", 0x2030: "AirPods (5th generation)", 0x2036: "AirPods (5th generation)",
        0x200E: "AirPods Pro", 0x2014: "AirPods Pro 2", 0x2024: "AirPods Pro 2 (USB-C)", 0x2027: "AirPods Pro 3",
        0x200A: "AirPods Max", 0x201F: "AirPods Max (USB-C)", 0x202D: "AirPods Max (USB-C)",
        0x2003: "Powerbeats3", 0x2005: "BeatsX", 0x2006: "Beats Solo3", 0x2012: "Beats Fit Pro"
    ]

    public static func isAirPods(vendor: UInt16?, product: UInt16?) -> Bool {
        guard vendor == appleCompanyID, let product else { return false }
        return models[product] != nil
    }

    /// The scan's first look at CoreBluetooth's manufacturer data (company id included): 29 bytes that start
    /// `4C 00 07 19`. Reads four bytes in place, allocates nothing.
    public static func isCandidate(_ manufacturerData: Data) -> Bool {
        guard manufacturerData.count == payloadLength + 2 else { return false }
        return manufacturerData.withUnsafeBytes { (raw: UnsafeRawBufferPointer) -> Bool in
            raw[0] == 0x4C && raw[1] == 0x00 && raw[2] == 0x07 && raw[3] == 0x19
        }
    }

    /// CoreBluetooth's `kCBAdvDataManufacturerData`: drops the company id, then `parse`.
    public static func parse(manufacturerData: Data) -> Broadcast? {
        guard isCandidate(manufacturerData) else { return nil }
        return parse(Array(manufacturerData.dropFirst(2)))
    }

    /// A payload after the two-byte company id. Nil unless exactly 27 bytes, type 0x07 and length 0x19.
    public static func parse(_ payload: [UInt8]) -> Broadcast? {
        guard payload.count == payloadLength, payload[0] == 0x07, payload[1] == 0x19 else { return nil }
        let model = UInt16(payload[3]) | UInt16(payload[4]) << 8
        let status = payload[5], pods = payload[6], power = payload[7], lid = payload[8]
        func bit(_ byte: UInt8, _ n: UInt8) -> Bool { byte & (1 << n) != 0 }
        func level(_ nibble: UInt8) -> Int? { nibble <= 10 ? Int(nibble) * 10 : nil }
        let senderLeft = bit(status, 5)
        let senderCharging = bit(power, 4), otherCharging = bit(power, 5)
        // A charging pod is not in an ear, whatever its in-ear bit says.
        let sender = Pod(level: level(pods & 0x0F), charging: senderCharging, inEar: bit(status, 1) && !senderCharging)
        let other = Pod(level: level(pods >> 4), charging: otherCharging, inEar: bit(status, 3) && !otherCharging)
        return Broadcast(modelId: model, senderIsLeft: senderLeft,
                         left: senderLeft ? sender : other, right: senderLeft ? other : sender,
                         case: Level(percent: level(power & 0x0F), charging: bit(power, 6)),
                         bothInCase: bit(status, 2), lidOpen: !bit(lid, 3))
    }

    public static func hexBytes(_ text: String) -> [UInt8]? {
        let clean = text.filter { !$0.isWhitespace }
        guard clean.count % 2 == 0 else { return nil }
        var bytes: [UInt8] = []
        var index = clean.startIndex
        while index < clean.endIndex {
            let next = clean.index(index, offsetBy: 2)
            guard let byte = UInt8(clean[index..<next], radix: 16) else { return nil }
            bytes.append(byte)
            index = next
        }
        return bytes
    }
}

/// A level 0–100 or unknown (nil), and whether it is charging.
public struct Level: Equatable {
    public var percent: Int?
    public var charging: Bool
    public init(percent: Int? = nil, charging: Bool = false) { self.percent = percent; self.charging = charging }
    public static let unknown = Level()
}

public struct Pod: Equatable {
    public var level: Int?
    public var charging: Bool
    public var inEar: Bool
    public init(level: Int?, charging: Bool, inEar: Bool) { self.level = level; self.charging = charging; self.inEar = inEar }
}

public struct Broadcast: Equatable {
    public var modelId: UInt16
    public var senderIsLeft: Bool
    public var left: Pod
    public var right: Pod
    public var `case`: Level
    public var bothInCase: Bool
    public var lidOpen: Bool
}

// MARK: - Headsets

public struct Headset: Equatable {
    public enum Kind: Equatable { case generic, airpods }

    /// The device address: a key in memory only, never logged, saved or sent.
    public let id: String
    public var name: String
    public var connected: Bool
    public var kind: Kind
    public var productId: UInt16?
    /// Generic headsets: the OS level. AirPods use `left`/`right` (see `battery`).
    public var single: Level = .unknown
    public var left: Level = .unknown
    public var right: Level = .unknown
    public var `case`: Level = .unknown
    public var inEarLeft: Bool?
    public var inEarRight: Bool?
    public var lidOpen: Bool?
    /// The OS gave AirPods levels directly (exact, while connected); they win over the broadcast.
    public var exact = false
    public var lastBroadcast: Date?
    public var lastConnected: Date?
    public var updated: Date?

    public init(id: String, name: String, connected: Bool, kind: Kind, productId: UInt16? = nil) {
        self.id = id; self.name = name; self.connected = connected; self.kind = kind; self.productId = productId
    }

    /// AirPods: the lower of the known pods; the case never counts. Generic: the OS level.
    public var battery: Level {
        guard kind == .airpods else { return single }
        let pods = [left, right].filter { $0.percent != nil }
        guard let low = pods.min(by: { $0.percent! < $1.percent! }) else { return single }
        return low
    }

    /// Levels show while connected, or for 2 minutes after an AirPods broadcast. Never stale ones.
    public func showsLevels(now: Date) -> Bool {
        connected || lastBroadcast.map { now.timeIntervalSince($0) < Headphones.broadcastFreshness } == true
    }

    /// Any of the AirPods parts has a level.
    public var partsKnown: Bool { [left, right, self.case].contains { $0.percent != nil } }
}

/// What the OS says about one paired device (IOBluetooth, or system_profiler as the fallback).
public struct DeviceReading: Equatable {
    public var id: String
    public var name: String
    public var connected: Bool
    public var vendorId: UInt16?
    public var productId: UInt16?
    public var single: Int?
    public var left: Int?
    public var right: Int?
    public var `case`: Int?
    public init(id: String, name: String, connected: Bool, vendorId: UInt16? = nil, productId: UInt16? = nil,
                single: Int? = nil, left: Int? = nil, right: Int? = nil, case: Int? = nil) {
        self.id = id; self.name = name; self.connected = connected; self.vendorId = vendorId; self.productId = productId
        self.single = single; self.left = left; self.right = right; self.case = `case`
    }
}

public struct HeadphonesSettings: Codable, Equatable {
    public var showConnected = true
    public var showCase = true
    public var lowBattery = true
    public init() {}
    private enum CodingKeys: String, CodingKey { case showConnected, showCase, lowBattery }
    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        showConnected = c.value(.showConnected, true)
        showCase = c.value(.showCase, true)
        lowBattery = c.value(.lowBattery, true)
    }
}

public enum Headphones {
    public static let broadcastFreshness: TimeInterval = 120
    /// The starting threshold; the prototype sets the final one (spec, Which broadcast is yours).
    public static let rssiThreshold = -70
    /// The strongest broadcast of a model within this window wins (spec, Which broadcast is yours).
    public static let strongestWindow: TimeInterval = 10
    public static let peekWindow: TimeInterval = 10
    public static let caseSeconds: TimeInterval = 6
    public static let peekSeconds: TimeInterval = 4
    public static let lowThresholds = [20, 10]
    /// Card rows: at most three.
    public static let maxRows = 3

    /// Bluetooth Class of Device: major class Audio/Video with minor wearable headset (1), hands-free (2)
    /// or headphones (6). An AirPods is a headset whatever its class (spec, Devices).
    public static func isHeadset(major: Int, minor: Int, vendor: UInt16?, product: UInt16?) -> Bool {
        if ProximityPairing.isAirPods(vendor: vendor, product: product) { return true }
        return major == 0x04 && [1, 2, 6].contains(minor)
    }

    /// Connected first, then the most recently connected; ties keep the OS order.
    public static func rows(_ headsets: [Headset]) -> [Headset] {
        let ordered = headsets.enumerated().sorted { a, b in
            if a.element.connected != b.element.connected { return a.element.connected }
            let ta = a.element.lastConnected ?? .distantPast, tb = b.element.lastConnected ?? .distantPast
            if ta != tb { return ta > tb }
            return a.offset < b.offset
        }
        return Array(ordered.map(\.element).prefix(maxRows))
    }
}

// MARK: - State

/// The headsets and everything that decides what shows: readings merged, broadcasts filtered, and
/// peeks planned. Pure and clock-driven, so tests and the debug channel use the same path as the radio.
public struct HeadphonesState {
    public enum Event: Equatable {
        case connected(String)
        case lidOpened(String)
        case lidClosed(String)
        case levels(String)
        case lowBattery(String, Int)
    }

    public private(set) var headsets: [Headset] = []
    /// Senders of matching, above-threshold broadcasts by model, then by sender: each signal of the last
    /// 10 seconds. A sender with none drops out.
    private var senders: [UInt16: [String: Sender]] = [:]
    private struct Sender {
        var signals: [(at: Date, rssi: Int)] = []
        var strongest: Int { signals.map(\.rssi).max() ?? Int.min }
    }
    private var lowFired: [String: Set<Int>] = [:]
    /// The first reading only seeds the list: a headset already connected when the module starts, or when
    /// access is granted, has not just connected.
    public private(set) var seeded: Bool
    /// Whether the last broadcast passed the checks and was applied (the debug channel's `counted`).
    public private(set) var lastCounted = false

    public init(headsets: [Headset] = []) {
        self.headsets = headsets
        seeded = !headsets.isEmpty
    }

    public var hasAirPods: Bool { headsets.contains { $0.kind == .airpods } }
    public var airPodsConnected: Bool { headsets.contains { $0.kind == .airpods && $0.connected } }
    public func headset(_ id: String) -> Headset? { headsets.first { $0.id == id } }

    /// The paired headsets as the OS lists them now. Disconnects drop levels; connects are events.
    public mutating func apply(_ readings: [DeviceReading], now: Date) -> [Event] {
        var events: [Event] = []
        var next: [Headset] = []
        for reading in readings {
            let kind: Headset.Kind = ProximityPairing.isAirPods(vendor: reading.vendorId, product: reading.productId) ? .airpods : .generic
            var headset = headset(reading.id) ?? Headset(id: reading.id, name: reading.name, connected: false, kind: kind, productId: reading.productId)
            let before = headset
            headset.name = reading.name
            headset.kind = kind
            headset.productId = reading.productId ?? headset.productId
            if reading.connected && !before.connected {
                headset.lastConnected = now
                if seeded { events.append(.connected(headset.id)) }
            }
            headset.connected = reading.connected
            if reading.connected {
                headset.single = Level(percent: reading.single.map(Self.clamp), charging: false)
                if kind == .airpods, reading.left != nil || reading.right != nil {
                    // The OS levels are exact; it reports the case as 0 when it doesn't know.
                    headset.exact = true
                    headset.left.percent = reading.left.map(Self.clamp)
                    headset.right.percent = reading.right.map(Self.clamp)
                    headset.case.percent = reading.case.flatMap { $0 > 0 ? Self.clamp($0) : nil } ?? headset.case.percent
                } else { headset.exact = false }
            } else {
                // No stale levels: a disconnected headset keeps only what a fresh broadcast says.
                headset.exact = false
                headset.single = .unknown
                lowFired[headset.id] = nil
                if !headset.showsLevels(now: now) { headset.clearLevels() }
            }
            if headset.levelsDiffer(from: before) {
                headset.updated = now
                if before.connected || !reading.connected { events.append(.levels(headset.id)) }
            }
            next.append(headset)
        }
        headsets = next
        seeded = true
        events += lowBatteryEvents(now: now)
        return events
    }

    /// One broadcast with its signal and sender (the platform's identifier for the advertiser). Returns
    /// nothing when it is not ours (spec, Which broadcast is yours).
    public mutating func apply(_ broadcast: Broadcast, rssi: Int, sender: String, now: Date, threshold: Int = Headphones.rssiThreshold) -> [Event] {
        lastCounted = false
        guard rssi >= threshold, rssi != 127, rssi > -127 else { return [] }
        let candidates = headsets.indices.filter { headsets[$0].kind == .airpods && headsets[$0].productId == broadcast.modelId }
        guard !candidates.isEmpty else { return [] }
        // Among this model's senders of the last 10 seconds, the one with the strongest signal in the window wins,
        // and its latest broadcast is used: a dip in its signal never holds back its newer state. On an equal
        // signal the most recent sender, this one, wins.
        var model = senders[broadcast.modelId, default: [:]]
        for (id, var entry) in model {
            entry.signals.removeAll { now.timeIntervalSince($0.at) >= Headphones.strongestWindow }
            model[id] = entry.signals.isEmpty ? nil : entry
        }
        var mine = model[sender] ?? Sender()
        mine.signals.append((now, rssi))
        model[sender] = mine
        senders[broadcast.modelId] = model
        guard model.values.allSatisfy({ $0.strongest <= mine.strongest }) else { return [] }
        lastCounted = true
        // Two paired AirPods of this model: the connected one; with none or several connected, the most recently connected.
        let connected = candidates.filter { headsets[$0].connected }
        let pool = connected.count == 1 ? connected : candidates
        let index = pool.enumerated().max { a, b in
            let ta = headsets[a.element].lastConnected ?? .distantPast, tb = headsets[b.element].lastConnected ?? .distantPast
            return ta != tb ? ta < tb : a.offset > b.offset
        }!.element
        var headset = headsets[index]
        let before = headset
        var events: [Event] = []
        headset.lastBroadcast = now
        if !(headset.connected && headset.exact) {
            headset.left = Level(percent: broadcast.left.level, charging: broadcast.left.charging)
            headset.right = Level(percent: broadcast.right.level, charging: broadcast.right.charging)
            headset.case = broadcast.case
        } else {
            // Exact OS levels win; the broadcast still says what charges.
            headset.left.charging = broadcast.left.charging
            headset.right.charging = broadcast.right.charging
            headset.case.charging = broadcast.case.charging
            if headset.case.percent == nil { headset.case.percent = broadcast.case.percent }
        }
        headset.inEarLeft = broadcast.left.inEar
        headset.inEarRight = broadcast.right.inEar
        // The lid bit means something only while a pod is in the case; out of it, it reads open.
        let wasOpen = before.lidOpen == true
        let inCase = broadcast.bothInCase || broadcast.left.charging || broadcast.right.charging
        headset.lidOpen = inCase ? broadcast.lidOpen : nil
        if headset.levelsDiffer(from: before) { headset.updated = now; events.append(.levels(headset.id)) }
        if headset.lidOpen == true && !wasOpen { events.insert(.lidOpened(headset.id), at: 0) }
        if headset.lidOpen != true && wasOpen { events.append(.lidClosed(headset.id)) }
        headsets[index] = headset
        return events + lowBatteryEvents(now: now)
    }

    /// Everything a broadcast said goes 2 minutes after the last counted one, connected or not; a connected
    /// AirPods keeps only what the OS gives. A lid that read open closes.
    public mutating func expire(now: Date) -> [Event] {
        var events: [Event] = []
        for index in headsets.indices {
            guard let last = headsets[index].lastBroadcast, now.timeIntervalSince(last) >= Headphones.broadcastFreshness else { continue }
            var headset = headsets[index]
            let before = headset
            headset.lastBroadcast = nil
            if headset.connected && headset.exact {
                // The OS levels stay; what charges, the case level and the ear and lid states came from the broadcast.
                headset.left.charging = false; headset.right.charging = false; headset.case = .unknown
                headset.inEarLeft = nil; headset.inEarRight = nil; headset.lidOpen = nil
            } else {
                let single = headset.single
                headset.clearLevels()
                headset.single = single
            }
            if headset.levelsDiffer(from: before) { headset.updated = now; events.append(.levels(headset.id)) }
            if before.lidOpen == true { events.append(.lidClosed(headset.id)) }
            headsets[index] = headset
        }
        return events
    }

    /// When the next broadcast-derived value expires, if any.
    public var nextExpiry: Date? {
        headsets.compactMap(\.lastBroadcast).min().map { $0.addingTimeInterval(Headphones.broadcastFreshness) }
    }

    /// Below 20% and again below 10%, once per threshold per connection, never while charging.
    private mutating func lowBatteryEvents(now: Date) -> [Event] {
        var events: [Event] = []
        for headset in headsets where headset.connected {
            let level = headset.battery
            guard let percent = level.percent, !level.charging else { continue }
            var fired = lowFired[headset.id, default: []]
            let crossed = Headphones.lowThresholds.filter { percent < $0 && !fired.contains($0) }
            guard let lowest = crossed.min() else { continue }
            fired.formUnion(crossed)
            lowFired[headset.id] = fired
            events.append(.lowBattery(headset.id, lowest))
        }
        return events
    }

    static func clamp(_ value: Int) -> Int { min(100, max(0, value)) }
}

extension Headset {
    mutating func clearLevels() {
        single = .unknown; left = .unknown; right = .unknown; self.case = .unknown
        inEarLeft = nil; inEarRight = nil; lidOpen = nil
    }

    func levelsDiffer(from other: Headset) -> Bool {
        single != other.single || left != other.left || right != other.right || self.case != other.case
            || inEarLeft != other.inEarLeft || inEarRight != other.inEarRight || connected != other.connected
    }
}

// MARK: - Peeks

/// One peek per headset within 10 seconds; a level arriving meanwhile updates the shown peek's text.
public struct HeadphonesPeekPlan {
    public enum Kind: Equatable { case connected, caseOpen, lowBattery(Int) }
    public enum Decision: Equatable {
        case show(Kind)
        /// Rewrite the shown peek's text for this headset.
        case update
        /// The shown peek becomes this kind: its text changes and it lasts as that kind does.
        case become(Kind)
        case nothing
    }

    private var shown: [String: (at: Date, kind: Kind)] = [:]
    public init() {}

    public mutating func decide(_ event: HeadphonesState.Event, settings: HeadphonesSettings, isShowing: (String) -> Bool, now: Date) -> Decision {
        func recent(_ id: String) -> (at: Date, kind: Kind)? {
            shown[id].flatMap { now.timeIntervalSince($0.at) < Headphones.peekWindow ? $0 : nil }
        }
        func show(_ id: String, _ kind: Kind) -> Decision {
            if recent(id) != nil { return isShowing(id) ? .update : .nothing }
            shown[id] = (now, kind)
            return .show(kind)
        }
        switch event {
        case .connected(let id): return settings.showConnected ? show(id, .connected) : .nothing
        case .lidOpened(let id):
            guard settings.showCase else { return .nothing }
            // The case opens while the connected peek shows: that peek becomes the case-open one.
            if let last = recent(id), last.kind == .connected, isShowing(id) {
                shown[id] = (last.at, .caseOpen)
                return .become(.caseOpen)
            }
            return show(id, .caseOpen)
        case .lowBattery(let id, let threshold): return settings.lowBattery ? show(id, .lowBattery(threshold)) : .nothing
        case .levels(let id): return recent(id) != nil && isShowing(id) ? .update : .nothing
        case .lidClosed: return .nothing
        }
    }

    public mutating func reset() { shown = [:] }
}

// MARK: - Text

public enum HeadphonesText {
    /// The Mac's charging mark before a level (spec: each platform uses its own glyph).
    public static let charging = "\u{26A1}\u{FE0E}"
    public static let unknown = "--"

    public static func level(_ level: Level) -> String {
        guard let percent = level.percent else { return unknown }
        return (level.charging ? charging : "") + L.t("headphones.level", percent)
    }

    /// "L 80% · R 70% · Case ⚡40%". `omitUnknown` (peeks) leaves unknown parts out; the card shows "--".
    public static func parts(_ headset: Headset, omitUnknown: Bool) -> String {
        partList(headset, omitUnknown: omitUnknown).map(\.text).joined(separator: " · ")
    }

    public struct Part: Equatable {
        public let text: String
        public let inEar: Bool
    }

    public static func partList(_ headset: Headset, omitUnknown: Bool) -> [Part] {
        let items: [(String, Level, Bool?)] = [("headphones.part.left", headset.left, headset.inEarLeft),
                                               ("headphones.part.right", headset.right, headset.inEarRight),
                                               ("headphones.part.case", headset.case, nil)]
        return items.compactMap { id, value, inEar in
            if omitUnknown && value.percent == nil { return nil }
            return Part(text: L.t(id, level(value)), inEar: inEar == true && value.percent != nil)
        }
    }

    /// The AirPods card row's second line (spec, Home card).
    public enum CardLine: Equatable { case parts, text(String), notConnected }

    public static func cardLine(_ headset: Headset) -> CardLine {
        if headset.partsKnown { return .parts }
        if headset.connected { return .text(headset.single.percent == nil ? L.t("headphones.connected") : level(headset.single)) }
        return .notConnected
    }

    /// The peek's trailing text.
    public static func peek(_ kind: HeadphonesPeekPlan.Kind, _ headset: Headset) -> String {
        switch kind {
        case .lowBattery:
            return L.t("headphones.peek.low-battery", level(Level(percent: headset.battery.percent)))
        case .caseOpen:
            return parts(headset, omitUnknown: true)
        case .connected:
            // The ring's level as text, for a shell without the ring; "Connected" when unknown.
            return headset.battery.percent == nil ? L.t("headphones.connected") : level(headset.battery)
        }
    }

    /// The battery ring's accessible name: "Battery 80%", or "Battery 80%, charging" as one sentence.
    public static func batteryLabel(level: Int, charging: Bool) -> String {
        let text = L.t("headphones.level", level)
        return charging ? L.t("headphones.battery-level-charging", text) : L.t("headphones.battery-level", text)
    }

    /// The connected peek's battery ring: `battery` (an AirPods' lower pod, else the OS level) and whether it
    /// charges. Nil for the other peeks and while the level is unknown ("Connected").
    public static func gauge(_ kind: HeadphonesPeekPlan.Kind, _ headset: Headset) -> (level: Int, charging: Bool)? {
        guard kind == .connected, let percent = headset.battery.percent else { return nil }
        return (percent, headset.battery.charging)
    }
}
