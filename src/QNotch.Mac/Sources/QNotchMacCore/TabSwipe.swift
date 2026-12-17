import Foundation

/// Sideways scrolling over the open panel that moves to the neighbouring tab (spec/panel-tabs.md,
/// Swipe between tabs). Follows one scroll gesture at a time: its axis, its travel and its single
/// switch. Pure, and timed by the events themselves, so nothing waits on a timer.
public struct TabSwipe {
    /// `next` is the tab to the right in the strip.
    public enum Step: String, CaseIterable { case next, previous }

    public enum Phase {
        /// An event without scroll phases.
        case wheel
        case mayBegin, began, changed, ended, cancelled
        case momentum
    }

    public struct Event {
        public let phase: Phase
        /// As `NSEvent.scrollingDeltaX` and `scrollingDeltaY`: a negative `dx` points toward the right end.
        public let dx: Double, dy: Double
        /// Points when true, lines of a wheel when false.
        public let precise: Bool
        /// Seconds on any steady clock.
        public let time: TimeInterval
        public init(phase: Phase, dx: Double = 0, dy: Double = 0, precise: Bool = true, time: TimeInterval = 0) {
            self.phase = phase; self.dx = dx; self.dy = dy; self.precise = precise; self.time = time
        }
    }

    /// Where a gesture started, which holds for all of it.
    public enum Start {
        case panel
        /// Over content that scrolls sideways itself: that content gets the whole gesture.
        case sidewaysContent
        /// Somewhere or at a time a swipe switches nothing. Its sideways travel still goes nowhere.
        case ignored
    }

    public enum Outcome: Equatable {
        /// For the content, after any events held before it.
        case pass
        /// Too early to tell the axis: keep the event until the next outcome.
        case hold
        /// For nobody, nor are the events held before it.
        case drop
        /// As `drop`, and the swipe switches tabs.
        case step(Step)
    }

    /// Horizontal travel that switches: points on a trackpad, lines from a wheel.
    public static let threshold = 50.0, wheelThreshold = 1.0
    /// A gesture with phases shows its axis once it has gone this far. A trackpad's first points are
    /// too coarse (1 and 0, or 1 and 1) to tell a swipe from a scroll.
    public static let axisTravel = 4.0
    /// Input without phases belongs together until it pauses for this long.
    public static let wheelGap: TimeInterval = 0.2

    private enum Axis { case undecided, vertical, sideways }
    private struct Gesture {
        var start: Start
        let phased: Bool
        var axis = Axis.undecided
        /// Travel until the axis is decided.
        var x = 0.0, y = 0.0
        /// Horizontal travel of the whole gesture.
        var points = 0.0, lines = 0.0
        var switched = false
        var last: TimeInterval

        /// macOS slows a wheel's single clicks down to a fraction of a line, so each counts as a whole one.
        mutating func travel(_ event: Event) {
            if event.precise { points += event.dx } else if event.dx != 0 { lines += (event.dx < 0 ? -1 : 1) * max(1, abs(event.dx)) }
        }
    }
    private var gesture: Gesture?

    public init() {}

    /// Forgets the gesture. What still arrives of it counts as having started elsewhere.
    public mutating func reset() { gesture = nil }

    /// `start` is asked once per gesture, at its first event. `blocked` is asked as long as the gesture can
    /// still switch: one that is blocked at any point stays ignored, also once nothing blocks it any more.
    public mutating func handle(_ event: Event, blocked: @autoclosure () -> Bool = false, start: () -> Start) -> Outcome {
        var current = continued(by: event) ?? begin(event, start: start)
        defer { gesture = current }
        guard current.start != .sidewaysContent else { return .pass }
        if current.start == .panel, current.axis != .vertical, !current.switched, blocked() { current.start = .ignored }
        current.travel(event)
        if current.axis == .undecided {
            current.x += event.dx
            current.y += event.dy
            let ending = [.ended, .cancelled, .momentum].contains(event.phase)
            if current.phased, !ending, max(abs(current.x), abs(current.y)) < Self.axisTravel { return .hold }
            if current.x == 0, current.y == 0 {
                // A wheel event without travel decides nothing; a gesture that ends without any is over.
                if current.phased { current.axis = .vertical }
                return .pass
            }
            current.axis = abs(current.x) >= 2 * abs(current.y) ? .sideways : .vertical
        }
        guard current.axis == .sideways else {
            current.last = event.time
            return .pass
        }
        if event.dx != 0 { current.last = event.time }
        let progress = current.points / Self.threshold + current.lines / Self.wheelThreshold
        guard !current.switched, abs(progress) >= 1 else { return .drop }
        current.switched = true
        return current.start == .panel ? .step(progress < 0 ? .next : .previous) : .drop
    }

    /// The gesture under way, when `event` belongs to it.
    private func continued(by event: Event) -> Gesture? {
        guard let gesture else { return nil }
        switch event.phase {
        case .mayBegin, .began: return nil
        case .changed, .ended, .cancelled, .momentum: return gesture.phased ? gesture : nil
        case .wheel: return !gesture.phased && event.time - gesture.last <= Self.wheelGap ? gesture : nil
        }
    }

    private func begin(_ event: Event, start: () -> Start) -> Gesture {
        var place = start()
        // Joined midway: it started on the collapsed notch, or before the last reset.
        if [.changed, .ended, .cancelled, .momentum].contains(event.phase), place == .panel { place = .ignored }
        return Gesture(start: place, phased: event.phase != .wheel, last: event.time)
    }

    /// The tab a step from `id` in the strip `ids`, nil past either end.
    public static func neighbour(of id: String, in ids: [String], _ step: Step) -> String? {
        guard let index = ids.firstIndex(of: id) else { return nil }
        let next = step == .next ? index + 1 : index - 1
        return ids.indices.contains(next) ? ids[next] : nil
    }
}
