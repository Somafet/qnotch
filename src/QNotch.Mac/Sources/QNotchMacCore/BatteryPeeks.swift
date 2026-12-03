import Foundation

/// One battery reading: its level, whether external power is connected, and whether it charges.
public struct PowerReading: Equatable {
    public var percent: Int
    public var external: Bool
    public var charging: Bool
    public init(percent: Int, external: Bool, charging: Bool) {
        self.percent = percent; self.external = external; self.charging = charging
    }
}

/// A battery peek (spec/battery-peeks.md, Peeks).
public enum BatteryPeek: Equatable {
    case charging(Int)
    case pluggedIn(Int)
    case onBattery(Int)
    /// `threshold` is 20 or 10.
    case low(Int, threshold: Int)
}

/// Decides which battery peek a new reading shows (spec/battery-peeks.md, When peeks fire). The
/// first reading after `reset()` only sets the starting point; a change in charging alone shows
/// nothing; each low threshold fires once per time on battery. macOS often reports external power
/// a moment before the battery starts charging, so charging that starts within `chargingWindow`
/// seconds of plugging in still counts as plugging in: the Plugged in peek becomes Charging.
public struct BatteryPeekTracker {
    public static let thresholds = [20, 10]
    public static let chargingWindow: TimeInterval = 3
    private(set) public var last: PowerReading?
    /// Low thresholds that have fired (or count as fired) since the last time on external power.
    private(set) public var shownLow: Set<Int> = []
    /// When external power arrived without charging (uptime seconds), while a late start of charging still counts.
    private var pluggedInAt: TimeInterval?

    public init() {}

    /// The next reading sets the starting point.
    public mutating func reset() { last = nil; shownLow = []; pluggedInAt = nil }

    /// The peek for `reading`, or nil. `power` and `low` are the two switches; a turned-off switch
    /// still moves the starting point and the thresholds, it only shows nothing. `now` is a
    /// monotonic time in seconds.
    public mutating func observe(_ reading: PowerReading?, power: Bool, low: Bool, now: TimeInterval = 0) -> BatteryPeek? {
        guard let reading else { reset(); return nil }
        defer { last = reading }
        guard let previous = last else {
            shownLow = Self.reached(reading.percent)
            return nil
        }
        if previous.external != reading.external {
            if reading.external {
                shownLow = []
                pluggedInAt = reading.charging ? nil : now
                guard power else { return nil }
                return reading.charging ? .charging(reading.percent) : .pluggedIn(reading.percent)
            }
            shownLow = Self.reached(reading.percent)
            pluggedInAt = nil
            return power ? .onBattery(reading.percent) : nil
        }
        if reading.external {
            guard reading.charging, !previous.charging, let since = pluggedInAt else { return nil }
            pluggedInAt = nil
            return power && now - since <= Self.chargingWindow ? .charging(reading.percent) : nil
        }
        let crossed = Self.reached(reading.percent).subtracting(shownLow)
        guard let threshold = crossed.min() else { return nil }
        shownLow.formUnion(crossed)
        return low ? .low(reading.percent, threshold: threshold) : nil
    }

    /// The thresholds a level is at or below.
    static func reached(_ percent: Int) -> Set<Int> { Set(thresholds.filter { percent <= $0 }) }
}
