import AppKit
import QNotchMacCore

/// A panel view that scrolls sideways itself while its content is wider than it. A gesture that
/// starts over it is its own, never a swipe between tabs.
protocol SidewaysScrolling: NSView { var scrollsSideways: Bool { get } }

/// Every scroll view inside the notch panel. AppKit's responsive scrolling reads the events after a
/// gesture's first one from the queue itself, the start of the next gesture included, so a swipe right
/// after scrolling a list would never reach `PanelScrolling`.
class PanelScrollView: NSScrollView, SidewaysScrolling {
    override class var isCompatibleWithResponsiveScrolling: Bool { false }
    var scrollsSideways: Bool { (documentView?.frame.width ?? 0) > contentView.bounds.width + 1 }
}

/// Scrolling over the open panel, before its content sees it: a sideways gesture switches tabs, or
/// does nothing, and anything else goes on to the content (spec/panel-tabs.md, Swipe between tabs).
/// Runs only on scroll events.
final class PanelScrolling: NSObject {
    /// Trackpad, More Gestures, Swipe between pages. Replaced by the checks.
    var followsPages: () -> Bool = { NSEvent.isSwipeTrackingFromScrollEventsEnabled }
    /// Replaced by the checks.
    var buttonHeld: () -> Bool = { NSEvent.pressedMouseButtons != 0 }
    /// Whether this window point is over the panel.
    var covers: (NSPoint) -> Bool = { _ in false }
    /// Something else is going on in the panel, such as edit mode.
    var busy: () -> Bool = { false }
    var swiped: ((TabSwipe.Step) -> Void)?

    private var swipe = TabSwipe()
    /// The start of a gesture whose axis is not known yet.
    private var held: [NSEvent] = []
    /// The view a gesture with phases started over. It gets the whole gesture, also when that scrolls
    /// another card under the pointer.
    private weak var target: NSView?
    /// When the gesture under way started.
    private var started: TimeInterval = 0
    /// When the last menu, or popover such as the share picker, closed; never, while one is open.
    private var menuClosed: TimeInterval = 0

    override init() {
        super.init()
        for name in [NSMenu.didBeginTrackingNotification, NSPopover.willShowNotification] {
            NotificationCenter.default.addObserver(self, selector: #selector(menuOpens), name: name, object: nil)
        }
        for name in [NSMenu.didEndTrackingNotification, NSPopover.didCloseNotification] {
            NotificationCenter.default.addObserver(self, selector: #selector(menuCloses), name: name, object: nil)
        }
    }
    @objc private func menuOpens() { menuClosed = .infinity }
    @objc private func menuCloses() { menuClosed = ProcessInfo.processInfo.systemUptime }

    /// Scrolling over a collapsed notch. The rest of its gesture is no swipe either if the panel opens
    /// meanwhile.
    func ignore(_ event: NSEvent) {
        held = []
        target = nil
        let input = TabSwipe.Event(event)
        // With phases, a gesture that goes on without its start here is known for one joined midway.
        if input.phase == .wheel { _ = swipe.handle(input, blocked: true) { .ignored } } else { swipe.reset() }
    }

    /// True when the event was dealt with here; false leaves it to the window.
    func handle(_ event: NSEvent, in panel: NotchPanel) -> Bool {
        let input = TabSwipe.Event(event)
        let outcome = swipe.handle(input, blocked: blocked(in: panel)) {
            started = event.timestamp
            // Fingers resting before they move are the start of the same gesture.
            if input.phase != .began || held.last?.phase != .mayBegin { held = [] }
            target = Self.view(at: event.locationInWindow, in: panel)
            if sequence(first: target, next: { $0?.superview }).contains(where: { ($0 as? SidewaysScrolling)?.scrollsSideways == true }) { return .sidewaysContent }
            return covers(event.locationInWindow) && followsPages() ? .panel : .ignored
        }
        switch outcome {
        case .hold:
            held.append(event)
            return true
        case .pass:
            // Wheel clicks go to whatever is under the pointer, one by one.
            guard input.phase != .wheel else { return false }
            let events = held + [event]
            held = []
            if let target, target.window === panel { events.forEach(target.scrollWheel) }
            return true
        case .drop:
            held = []
            return true
        case .step(let step):
            held = []
            swiped?(step)
            return true
        }
    }

    /// Scrolling made during a press or a menu can arrive after it: a control that follows a drag, and
    /// a menu, leave scroll events in the queue. A press or menu that came and went between two events of
    /// the gesture counts too.
    private func blocked(in panel: NotchPanel) -> Bool {
        buttonHeld() || started <= max(panel.pressHandled, menuClosed) || busy()
    }

    private static func view(at point: NSPoint, in panel: NSWindow) -> NSView? {
        guard let content = panel.contentView else { return nil }
        return content.hitTest(content.superview?.convert(point, from: nil) ?? point)
    }
}

extension TabSwipe.Event {
    init(_ event: NSEvent) {
        let phase: TabSwipe.Phase
        if !event.momentumPhase.isEmpty { phase = .momentum }
        else if event.phase.contains(.mayBegin) { phase = .mayBegin }
        else if event.phase.contains(.began) { phase = .began }
        else if event.phase.contains(.ended) { phase = .ended }
        else if event.phase.contains(.cancelled) { phase = .cancelled }
        else if event.phase.isEmpty { phase = .wheel }
        else { phase = .changed }
        self.init(phase: phase, dx: event.scrollingDeltaX, dy: event.scrollingDeltaY, precise: event.hasPreciseScrollingDeltas, time: event.timestamp)
    }
}

/// Scroll events for the debug channel and the checks, as a device would send them to a window.
/// They go through `NotchPanel.sendEvent`, like real ones.
enum ScrollEvents {
    /// `precise`: a trackpad's points, else a wheel's lines.
    static func event(_ phase: TabSwipe.Phase, dx: Double = 0, dy: Double = 0, precise: Bool = true, at point: NSPoint,
                      time: TimeInterval = ProcessInfo.processInfo.systemUptime) -> NSEvent? {
        guard let event = CGEvent(scrollWheelEvent2Source: nil, units: precise ? .pixel : .line, wheelCount: 2,
                                  wheel1: Int32(dy.rounded()), wheel2: Int32(dx.rounded()), wheel3: 0) else { return nil }
        let phases: [TabSwipe.Phase: CGScrollPhase] = [.began: .began, .changed: .changed, .ended: .ended, .cancelled: .cancelled, .mayBegin: .mayBegin]
        if let phase = phases[phase] { event.setIntegerValueField(.scrollWheelEventScrollPhase, value: Int64(phase.rawValue)) }
        if phase == .momentum { event.setIntegerValueField(.scrollWheelEventMomentumPhase, value: Int64(CGMomentumScrollPhase.continuous.rawValue)) }
        // Without a window the event's location reads back as a screen point, y up from the main
        // display's bottom edge: this puts the window point there.
        event.location = CGPoint(x: point.x, y: (NSScreen.screens.first?.frame.height ?? 0) - point.y)
        event.timestamp = CGEventTimestamp(max(0, time) * 1_000_000_000)
        return NSEvent(cgEvent: event)
    }

    /// One whole trackpad gesture: fingers down, `dx` and `dy` of travel, fingers up, then `momentum`
    /// more sideways travel.
    static func gesture(dx: Double = 0, dy: Double = 0, momentum: Double = 0, at point: NSPoint) -> [NSEvent] {
        let steps = 10.0
        var events = [event(.mayBegin, at: point), event(.began, dx: dx / steps, dy: dy / steps, at: point)]
        for _ in 1..<Int(steps) { events.append(event(.changed, dx: dx / steps, dy: dy / steps, at: point)) }
        events.append(event(.ended, at: point))
        if momentum != 0 { for _ in 0..<5 { events.append(event(.momentum, dx: momentum / 5, at: point)) } }
        return events.compactMap { $0 }
    }

    /// One swipe to the tab beside this one, twice as far as it takes.
    static func swipe(_ step: TabSwipe.Step, at point: NSPoint) -> [NSEvent] {
        gesture(dx: (step == .next ? -2 : 2) * TabSwipe.threshold, at: point)
    }
}
