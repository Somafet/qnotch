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

/// Decides which battery peek a new reading shows (spec/battery-peeks.md, When peeks fire; the same
/// rule as Windows BatteryPeekRule). The first reading after `reset()` (start, wake, a switch turned
/// on) only sets the starting point. A change of power source shows Charging, Plugged in or On
/// battery; a change in charging alone shows nothing. On battery, dropping to 20% and to 10% warns
/// once each. Thresholds the level is already at or below when going on battery, or at a starting
/// point, count as shown; plugging in arms both again. The OS can report external power before
/// charging starts, so plugging in below 95% without charging waits one reading (`pending`) before
/// it picks Charging or Plugged in, and a reading back on battery then shows nothing. A switch that
/// is off still moves the state, it only hides the peek.
public struct BatteryPeekTracker {
    /// Below this level, external power without charging waits for the next reading.
    public static let decideAtOnce = 95
    private var started = false
    private var external = false
    private var shown20 = false
    private var shown10 = false
    /// The power source just became external and the next reading decides between Charging and Plugged in.
    private(set) public var pending = false

    public init() {}

    /// The next reading sets the starting point.
    public mutating func reset() { started = false; pending = false }

    /// The peek for `reading` (nil: no battery), or nil. `power` and `low` are the two switches.
    public mutating func observe(_ reading: PowerReading?, power: Bool, low: Bool) -> BatteryPeek? {
        guard let reading else { started = false; pending = false; return nil }
        let level = reading.percent
        guard started else {
            started = true
            external = reading.external
            arm(level)
            return nil
        }
        if pending {
            pending = false
            // Unplugged again before charging settled: a brief contact, no peek either way.
            guard reading.external else { external = false; arm(level); return nil }
            return plugged(reading, power: power)
        }
        if reading.external != external {
            external = reading.external
            arm(level)
            if !external { return power ? .onBattery(level) : nil }
            if !reading.charging && level < Self.decideAtOnce { pending = true; return nil }
            return plugged(reading, power: power)
        }
        guard !external else { return nil }
        if level <= 10 && !shown10 { shown10 = true; shown20 = true; return low ? .low(level, threshold: 10) : nil }
        if level <= 20 && !shown20 { shown20 = true; return low ? .low(level, threshold: 20) : nil }
        return nil
    }

    private func plugged(_ reading: PowerReading, power: Bool) -> BatteryPeek? {
        guard power else { return nil }
        return reading.charging ? .charging(reading.percent) : .pluggedIn(reading.percent)
    }

    private mutating func arm(_ level: Int) {
        shown20 = !external && level <= 20
        shown10 = !external && level <= 10
    }
}
