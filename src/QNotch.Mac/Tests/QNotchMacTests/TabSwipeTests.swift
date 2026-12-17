import XCTest
import AppKit
import QNotchMacCore
@testable import QNotchMac

/// Swipe between tabs (spec/panel-tabs.md): one gesture's axis, threshold, single switch and end.
final class TabSwipeTests: XCTestCase {
    typealias Event = TabSwipe.Event
    private var swipe = TabSwipe()
    private var start = TabSwipe.Start.panel
    private var blocked = false

    override func setUp() { swipe = TabSwipe(); start = .panel; blocked = false }

    private func feed(_ events: [Event]) -> [TabSwipe.Outcome] { events.map { swipe.handle($0, blocked: self.blocked) { self.start } } }
    private func steps(_ events: [Event]) -> [TabSwipe.Step] {
        feed(events).compactMap { if case .step(let step) = $0 { return step } else { return nil } }
    }
    /// A trackpad gesture of equal moves.
    private func gesture(_ dx: Double, _ dy: Double = 0, moves: Int = 10, end: TabSwipe.Phase = .ended) -> [Event] {
        [Event(phase: .began, dx: dx / Double(moves), dy: dy / Double(moves))]
            + (1..<moves).map { _ in Event(phase: .changed, dx: dx / Double(moves), dy: dy / Double(moves)) } + [Event(phase: end)]
    }
    private func wheel(_ dx: Double, _ dy: Double = 0, at time: TimeInterval, precise: Bool = false) -> Event {
        Event(phase: .wheel, dx: dx, dy: dy, precise: precise, time: time)
    }

    // MARK: Axis

    func testTheStartOfAGestureDecidesItsAxis() {
        XCTAssertEqual(steps(gesture(-100)), [.next])
        XCTAssertEqual(steps(gesture(100)), [.previous])
        XCTAssertEqual(steps(gesture(-100, 50)), [.next], "twice as far sideways is sideways")
        XCTAssertEqual(steps(gesture(-100, 51)), [], "less than twice is vertical")
        XCTAssertEqual(steps(gesture(0, 400)), [])
        // Vertical first, then far sideways: still vertical, and all of it is the content's.
        let turned = [Event(phase: .began, dy: -10)] + gesture(-300).dropFirst()
        XCTAssertEqual(feed(turned), Array(repeating: .pass, count: turned.count))
        // Sideways first: its later vertical travel is for nobody, also once it has switched.
        let drifting = [Event(phase: .began, dx: -10)] + gesture(-60, 300).dropFirst()
        XCTAssertFalse(feed(drifting).contains(.pass))
    }

    func testTheFirstPointsAreHeldUntilTheAxisShows() {
        let limit = TabSwipe.axisTravel
        XCTAssertEqual(feed([Event(phase: .mayBegin), Event(phase: .began, dx: 1, dy: 0), Event(phase: .changed, dx: 0, dy: limit - 1), Event(phase: .changed, dx: 0, dy: 1)]),
                       [.hold, .hold, .hold, .pass])
        XCTAssertEqual(feed([Event(phase: .began, dx: 0, dy: 1), Event(phase: .changed, dx: -limit, dy: 0), Event(phase: .changed, dx: -TabSwipe.threshold)]),
                       [.hold, .drop, .step(.next)], "one point of drift first does not make a swipe vertical")
        // A gesture that ends before it shows an axis goes by what there is of it.
        XCTAssertEqual(feed([Event(phase: .began, dy: 1), Event(phase: .ended)]), [.hold, .pass])
        XCTAssertEqual(feed([Event(phase: .began, dx: 1), Event(phase: .ended)]), [.hold, .drop])
        XCTAssertEqual(feed([Event(phase: .mayBegin), Event(phase: .cancelled)]), [.hold, .pass])
    }

    // MARK: Threshold and one switch per gesture

    func testSwitchesOnceWhenItsTravelReachesTheThreshold() {
        let threshold = TabSwipe.threshold
        XCTAssertEqual(steps(gesture(-(threshold - 1), moves: 7)), [])
        XCTAssertEqual(steps(gesture(-threshold, moves: 5)), [.next])
        XCTAssertEqual(steps(gesture(-threshold * 8)), [.next], "several thresholds' worth still moves one tab")
        // Net travel: there and back again is no swipe, and the other way counts from zero.
        XCTAssertEqual(steps([Event(phase: .began, dx: -threshold / 2), Event(phase: .changed, dx: threshold), Event(phase: .changed, dx: threshold / 2)]), [.previous])
        XCTAssertEqual(steps(gesture(-threshold) + gesture(-threshold)), [.next, .next], "two tabs take two swipes")
    }

    func testMomentumBelongsToItsGesture() {
        let momentum = (0..<5).map { _ in Event(phase: .momentum, dx: -TabSwipe.threshold) }
        XCTAssertEqual(feed(gesture(-100) + momentum).suffix(5), Array(repeating: .drop, count: 5))
        XCTAssertEqual(steps(gesture(-TabSwipe.threshold / 2) + momentum), [.next], "a short flick switches with its momentum, once")
        // A vertical gesture's momentum is the content's, whatever its direction.
        XCTAssertEqual(feed(gesture(0, 100) + momentum).suffix(5), Array(repeating: .pass, count: 5))
        // The next gesture starts anew, also while the last one's momentum is running.
        XCTAssertEqual(steps(gesture(-100) + momentum.prefix(1) + [Event(phase: .mayBegin)] + gesture(100)), [.next, .previous])
        XCTAssertEqual(steps(gesture(-100, end: .cancelled) + gesture(-100)), [.next, .next])
    }

    // MARK: Input without phases

    func testAWheelGestureEndsWhenItPauses() {
        let gap = TabSwipe.wheelGap
        XCTAssertEqual(steps([wheel(-1, at: 10)]), [.next], "one tilt click switches")
        XCTAssertEqual(steps([wheel(0.1, at: 20)]), [.previous], "also when macOS reports it as a fraction of a line")
        XCTAssertEqual(steps((0..<20).map { wheel(-1, at: 30 + Double($0) * gap * 0.9) }), [.next], "held tilt")
        XCTAssertEqual(steps([wheel(-1, at: 40), wheel(-1, at: 40 + gap * 1.5)]), [.next, .next])
        // Vertical input keeps coming: a scroll is one gesture however long it takes, its sideways drift included.
        XCTAssertEqual(feed((0..<20).map { wheel(0, -1, at: 45 + Double($0) * gap * 0.9) } + [wheel(-1, at: 45 + gap * 18)]), Array(repeating: .pass, count: 21))
        // Vertical clicks do not keep a tilt going, and go nowhere until it has ended.
        XCTAssertEqual(feed([wheel(-1, at: 50), wheel(0, 1, at: 50 + gap * 0.9), wheel(0, 1, at: 50 + gap * 1.2)]), [.step(.next), .drop, .pass])
        // A tilt in the middle of scrolling down is part of that.
        XCTAssertEqual(steps((0..<20).map { wheel(0, -1, at: 60 + Double($0) * gap * 0.5) } + [wheel(-1, at: 60 + gap * 10)]), [])
        XCTAssertEqual(feed([wheel(0, 0, at: 70), wheel(-1, at: 70.1)]), [.pass, .step(.next)], "an event without travel decides nothing")
    }

    func testPreciseInputWithoutPhasesCountsPoints() {
        XCTAssertEqual(feed([wheel(0, 1, at: 1, precise: true)]), [.pass], "never held: nothing would release it")
        let points = (0..<10).map { wheel(-TabSwipe.threshold / 5, at: 2 + Double($0) * 0.01, precise: true) }
        XCTAssertEqual(feed(points).firstIndex(of: .step(.next)), 4)
        XCTAssertEqual(steps(points.map { wheel($0.dx, at: $0.time + 5, precise: true) }), [.next])
    }

    // MARK: Where it starts

    func testOverSidewaysContentTheWholeGestureIsItsOwn() {
        start = .sidewaysContent
        let events = gesture(-400) + [Event(phase: .momentum, dx: -100)]
        XCTAssertEqual(feed(events), Array(repeating: .pass, count: events.count))
        XCTAssertEqual(feed([wheel(-1, at: 5)]), [.pass])
        // The next gesture asks again.
        start = .panel
        XCTAssertEqual(steps(gesture(-400)), [.next])
    }

    func testAnIgnoredGestureSwitchesNothingAndStillReachesNobody() {
        start = .ignored
        XCTAssertFalse(feed(gesture(-400, 100)).contains { $0 == .pass || $0 == .step(.next) })
        XCTAssertEqual(feed(gesture(0, 400)).last, .pass)
    }

    func testAGestureBlockedAtAnyPointStaysIgnoredUntilItEnds() {
        let events = gesture(-400), threshold = TabSwipe.threshold
        for at in [0, 1] { // before 50 points
            var steps: [TabSwipe.Outcome] = []
            for (index, event) in events.enumerated() {
                blocked = index == at
                steps += feed([event])
            }
            XCTAssertFalse(steps.contains(.step(.next)) || steps.contains(.pass), "blocked at event \(at)")
            XCTAssertEqual(feed([Event(phase: .momentum, dx: -threshold)]), [.drop])
        }
        XCTAssertEqual(steps(events), [.next], "the next gesture starts anew")
        // A held tilt too, until it pauses.
        blocked = true
        XCTAssertEqual(steps([wheel(-1, at: 10)]), [])
        blocked = false
        XCTAssertEqual(steps([wheel(-1, at: 10.1), wheel(-1, at: 10.2), wheel(-1, at: 10.5)]), [.next])
        // Scrolling and content that scrolls sideways never ask.
        blocked = true
        XCTAssertEqual(feed(gesture(0, 400)).last, .pass)
        start = .sidewaysContent
        XCTAssertEqual(Set(feed(events).map { $0 == .pass }), [true])
    }

    func testAGestureJoinedMidwayNeverSwitches() {
        // Began over the collapsed notch, which opened under it.
        XCTAssertEqual(steps(Array(gesture(-400).dropFirst())), [])
        _ = feed([Event(phase: .began, dx: -20)])
        swipe.reset()
        XCTAssertEqual(steps(Array(gesture(-400).dropFirst())), [])
        XCTAssertEqual(steps(gesture(-400)), [.next])
    }

    // MARK: The strip

    func testNeighboursStopAtBothEnds() {
        let ids = ["home", "search", "media"]
        XCTAssertEqual(TabSwipe.neighbour(of: "home", in: ids, .next), "search")
        XCTAssertEqual(TabSwipe.neighbour(of: "media", in: ids, .previous), "search")
        XCTAssertNil(TabSwipe.neighbour(of: "home", in: ids, .previous))
        XCTAssertNil(TabSwipe.neighbour(of: "media", in: ids, .next))
        XCTAssertNil(TabSwipe.neighbour(of: "gone", in: ids, .next))
    }
}

private final class Recorder: NSView {
    var got: [NSEvent] = []
    override func scrollWheel(with event: NSEvent) { got.append(event) }
}
private final class Wide: NSView, SidewaysScrolling {
    var scrollsSideways = true
    var got = 0
    override func scrollWheel(with event: NSEvent) { got += 1 }
}

/// What reaches the panel's content, with real events through a window that is never shown.
final class PanelScrollingTests: XCTestCase {
    private var panel: NotchPanel!
    private let left = Recorder(frame: NSRect(x: 0, y: 0, width: 100, height: 100)), wide = Wide(frame: NSRect(x: 100, y: 0, width: 100, height: 100))
    private let scrolling = PanelScrolling()
    private var steps: [TabSwipe.Step] = []
    private let onLeft = NSPoint(x: 50, y: 50), onWide = NSPoint(x: 150, y: 50)

    override func setUp() {
        _ = NSApplication.shared
        panel = NotchPanel(contentRect: NSRect(x: 0, y: 0, width: 200, height: 100), styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: true)
        panel.isReleasedWhenClosed = false
        panel.contentView?.addSubview(left)
        panel.contentView?.addSubview(wide)
        scrolling.followsPages = { true }
        scrolling.buttonHeld = { false }
        scrolling.covers = { _ in true }
        scrolling.swiped = { [unowned self] in self.steps.append($0) }
        panel.scrolled = { [unowned self] in self.scrolling.handle($0, in: self.panel) }
    }
    private func send(_ events: [NSEvent]) { events.forEach(panel.sendEvent) }

    func testSyntheticEventsReadAsADevicesOwn() throws {
        let event = try XCTUnwrap(ScrollEvents.event(.began, dx: -7, dy: 3, at: onLeft, time: 12.5))
        XCTAssertEqual(event.locationInWindow, onLeft)
        XCTAssertEqual(event.timestamp, 12.5, accuracy: 0.001)
        let read = TabSwipe.Event(event)
        XCTAssertEqual(read.phase, .began)
        XCTAssertTrue(read.precise)
        XCTAssertEqual(read.dx, -7)
        XCTAssertEqual(read.dy, 3)
        for phase in [TabSwipe.Phase.mayBegin, .changed, .ended, .cancelled, .momentum, .wheel] {
            XCTAssertEqual(TabSwipe.Event(try XCTUnwrap(ScrollEvents.event(phase, precise: phase != .wheel, at: onLeft))).phase, phase)
        }
        XCTAssertFalse(TabSwipe.Event(try XCTUnwrap(ScrollEvents.event(.wheel, dx: -1, precise: false, at: onLeft))).precise)
    }

    func testAVerticalGestureReachesItsViewWholeAndInOrder() {
        let events = ScrollEvents.gesture(dx: 10, dy: -100, at: onLeft)
        // The content moves away under the pointer: the gesture stays with the view it started over.
        send(Array(events.prefix(4)))
        left.setFrameOrigin(NSPoint(x: 0, y: 500))
        send(Array(events.dropFirst(4)))
        XCTAssertEqual(left.got, events)
        XCTAssertEqual(steps, [])
        // Once its view is gone, so is the gesture.
        left.setFrameOrigin(.zero)
        left.got = []
        send(Array(events.prefix(4)))
        left.removeFromSuperview()
        send(Array(events.dropFirst(4)))
        XCTAssertEqual(left.got.count, 4)
    }

    func testNoPartOfASidewaysGestureReachesTheContent() {
        for follows in [true, false] {
            scrolling.followsPages = { follows }
            send(ScrollEvents.gesture(dx: -200, dy: 100, momentum: -200, at: onLeft))
            XCTAssertEqual(steps, follows ? [.next] : [], "Swipe between pages \(follows)")
            XCTAssertEqual(left.got, [])
            steps = []
        }
    }

    func testContentThatScrollsSidewaysKeepsItsGestures() {
        let events = ScrollEvents.gesture(dx: -200, at: onWide)
        send(events)
        XCTAssertEqual(wide.got, events.count)
        XCTAssertEqual(steps, [])
        wide.scrollsSideways = false
        send(events)
        XCTAssertEqual(wide.got, events.count)
        XCTAssertEqual(steps, [.next])
    }

    func testAHeldButtonAndTheScrollingMadeDuringAPressSwitchNothing() throws {
        scrolling.buttonHeld = { true }
        send(ScrollEvents.swipe(.next, at: onLeft))
        scrolling.buttonHeld = { false }
        // Made before the press was dealt with, delivered after it.
        let queued = ScrollEvents.swipe(.next, at: onLeft)
        let press = try XCTUnwrap(NSEvent.mouseEvent(with: .leftMouseDown, location: NSPoint(x: -5, y: -5), modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime,
                                                     windowNumber: panel.windowNumber, context: nil, eventNumber: 0, clickCount: 1, pressure: 1))
        panel.sendEvent(press)
        send(queued)
        XCTAssertEqual(steps, [])
        send(ScrollEvents.swipe(.previous, at: onLeft))
        XCTAssertEqual(steps, [.previous])
        // A click between two events of a gesture, with no button down at either.
        let interrupted = ScrollEvents.swipe(.next, at: onLeft)
        send(Array(interrupted.prefix(3)))
        panel.sendEvent(press)
        send(Array(interrupted.dropFirst(3)))
        XCTAssertEqual(steps, [.previous])
    }

    func testABlockHoldsForTheRestOfItsGesture() {
        let blocks: [(String, (Bool) -> Void)] = [
            ("held button", { [unowned self] on in self.scrolling.buttonHeld = { on } }),
            ("edit mode, the drop screen or game mode", { [unowned self] on in self.scrolling.busy = { on } }),
            ("menu", { on in NotificationCenter.default.post(name: on ? NSMenu.didBeginTrackingNotification : NSMenu.didEndTrackingNotification, object: nil) }),
            ("share picker", { on in NotificationCenter.default.post(name: on ? NSPopover.willShowNotification : NSPopover.didCloseNotification, object: nil) }),
        ]
        for (name, block) in blocks {
            let events = ScrollEvents.swipe(.next, at: onLeft)
            block(true)
            send(Array(events.prefix(3)))
            block(false)
            send(Array(events.dropFirst(3)))
            XCTAssertEqual(steps, [], name)
            send(ScrollEvents.swipe(.next, at: onLeft))
            XCTAssertEqual(steps, [.next], "after the \(name)")
            steps = []
        }
        // What was made while a menu was open and arrives once it has closed.
        NotificationCenter.default.post(name: NSMenu.didBeginTrackingNotification, object: nil)
        let queued = ScrollEvents.swipe(.next, at: onLeft)
        NotificationCenter.default.post(name: NSMenu.didEndTrackingNotification, object: nil)
        send(queued)
        XCTAssertEqual(steps, [])
        XCTAssertEqual(left.got, [])
    }

    func testAGestureThatStartsOverTheCollapsedNotchIsNoSwipe() throws {
        func tilt(_ time: TimeInterval) throws -> NSEvent { try XCTUnwrap(ScrollEvents.event(.wheel, dx: -1, precise: false, at: onLeft, time: time)) }
        let start = ProcessInfo.processInfo.systemUptime
        // The panel opens under a held tilt, which counts again after a pause.
        for step in 0..<3 { scrolling.ignore(try tilt(start + Double(step) * 0.1)) }
        send(try (3..<6).map { try tilt(start + Double($0) * 0.1) })
        XCTAssertEqual(steps, [])
        send([try tilt(start + 0.8)])
        XCTAssertEqual(steps, [.next])
        // The same for a trackpad, whose scrolling goes on in the panel.
        let events = ScrollEvents.swipe(.next, at: onLeft)
        events.prefix(3).forEach(scrolling.ignore)
        send(Array(events.dropFirst(3)))
        XCTAssertEqual(steps, [.next])
        let scroll = ScrollEvents.gesture(dy: -100, at: onLeft)
        scroll.prefix(3).forEach(scrolling.ignore)
        send(Array(scroll.dropFirst(3)))
        XCTAssertEqual(left.got, Array(scroll.dropFirst(3)))
    }

    func testWheelClicksGoToTheWindowUnlessSideways() throws {
        let now = ProcessInfo.processInfo.systemUptime
        XCTAssertFalse(scrolling.handle(try XCTUnwrap(ScrollEvents.event(.wheel, dy: -1, precise: false, at: onLeft, time: now)), in: panel))
        XCTAssertTrue(scrolling.handle(try XCTUnwrap(ScrollEvents.event(.wheel, dx: 1, precise: false, at: onLeft, time: now + 1)), in: panel))
        XCTAssertEqual(steps, [.previous])
    }

    func testPanelScrollViewsLeaveTheirEventsToTheWindow() {
        XCTAssertFalse(PanelScrollView.isCompatibleWithResponsiveScrolling)
        XCTAssertFalse(HomeView.isCompatibleWithResponsiveScrolling)
        XCTAssertFalse(SheetScrollView.isCompatibleWithResponsiveScrolling)
        let scroll = PanelScrollView(frame: NSRect(x: 0, y: 0, width: 100, height: 100))
        XCTAssertFalse(scroll.scrollsSideways)
        scroll.documentView = NSView(frame: NSRect(x: 0, y: 0, width: 100, height: 400))
        XCTAssertFalse(scroll.scrollsSideways)
        scroll.documentView?.setFrameSize(NSSize(width: 150, height: 400))
        XCTAssertTrue(scroll.scrollsSideways)
    }
}
