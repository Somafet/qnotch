import AppKit
import QNotchMacCore

/// tab-swipe (spec/panel-tabs.md, Swipe between tabs): synthetic scroll events through
/// `NotchPanel.sendEvent` on the real open panel. Whatever this Mac's Swipe between pages setting is,
/// both of its values are checked. Scrolling the content is never sent over Volume, which would change
/// this Mac's real volume.
enum TabSwipeSmoke {
    private static func require(_ value: Bool, _ message: String) throws {
        if !value { throw NativeSmokeTest.Failure("tab-swipe", message) }
    }

    /// Swipes on, and no mouse button held, until the returned closure runs.
    static func ignoreThisMac(_ shell: ShellController) -> () -> Void {
        let scrolling = shell.scrolling
        let followsPages = scrolling.followsPages, buttonHeld = scrolling.buttonHeld
        scrolling.followsPages = { true }
        scrolling.buttonHeld = { false }
        return { scrolling.followsPages = followsPages; scrolling.buttonHeld = buttonHeld }
    }

    static func exercise(_ run: SnapshotRun, done: @escaping (Error?) -> Void) {
        let shell = run.shell
        let general = shell.general
        let restoreScrolling = ignoreThisMac(shell)
        func finish(_ error: Error?) {
            restoreScrolling()
            shell.setEditing(false)
            shell.endDropScreen()
            shell.selectTab("home")
            shell.close(restoreFocus: false)
            shell.updateGeneral { $0 = general }
            if error == nil { run.pass("tab-swipe") }
            done(error)
        }
        do {
            shell.close(restoreFocus: false)
            // Off since its own check; its demo session runs no shell.
            shell.updateGeneral { $0.setEnabled("terminal", true) }
            try checkStrip(shell)
            try checkHiddenTabs(shell)
            try checkIgnored(shell)
            try checkWheel(shell)
            try checkContent(shell)
            try checkSheetStrip(shell)
        } catch { return finish(error) }
        checkScrolling(shell, done: finish)
    }

    // MARK: Parts

    private static func send(_ events: [NSEvent], to shell: ShellController) { events.forEach(shell.panel.sendEvent) }

    private static func center(_ view: NSView) -> NSPoint { view.convert(NSPoint(x: view.bounds.midX, y: view.bounds.midY), to: nil) }

    private static func body(_ shell: ShellController) throws -> NSPoint {
        shell.panel.contentView?.layoutSubtreeIfNeeded()
        guard let body = shell.currentBody, body.window === shell.panel else { throw NativeSmokeTest.Failure("tab-swipe", "No content for the \(shell.activeTab) tab") }
        return center(body)
    }

    private static func hover(_ shell: ShellController, tab: String) throws {
        shell.close(restoreFocus: false)
        shell.open(keyboard: false, recordAction: false, on: shell.activeID)
        shell.selectTab(tab)
        try require(shell.state.presentation == .hover && shell.activeTab == tab, "The panel did not open on \(tab) without the keyboard")
    }

    /// The whole strip, one tab per swipe, on a panel opened by hover.
    private static func checkStrip(_ shell: ShellController) throws {
        try hover(shell, tab: "home")
        let strip = shell.shownTabIDs, far = TabSwipe.threshold * 4
        try require(strip.count >= 3 && strip.contains("terminal") && strip.contains("calculator"), "Too few tabs to swipe between: \(strip)")
        send(ScrollEvents.gesture(dx: -far, dy: far / 5, momentum: -far, at: try body(shell)), to: shell)
        try require(shell.activeTab == strip[1], "One long gesture from Home showed \(shell.activeTab), not \(strip[1])")
        send(ScrollEvents.gesture(dx: far, momentum: far, at: try body(shell)), to: shell)
        try require(shell.activeTab == "home", "A gesture the other way did not come back to Home")
        send(ScrollEvents.gesture(dx: far, at: try body(shell)), to: shell)
        try require(shell.activeTab == "home", "A swipe past the first tab showed \(shell.activeTab)")
        for id in strip.dropFirst() {
            send(ScrollEvents.swipe(.next, at: try body(shell)), to: shell)
            try require(shell.activeTab == id, "A swipe showed \(shell.activeTab), not \(id)")
            try require(shell.state.presentation == .hover && !shell.panel.canBecomeKey && !shell.panel.isKeyWindow, "Swiping onto \(id) gave the panel the keyboard")
            try checkScrollViews(shell)
        }
        send(ScrollEvents.swipe(.next, at: try body(shell)), to: shell)
        try require(shell.activeTab == strip.last, "A swipe past the last tab showed \(shell.activeTab)")
        // With the keyboard, the new tab takes it as after a click.
        guard let before = TabSwipe.neighbour(of: "calculator", in: strip, .previous) else { return }
        shell.selectTab(before)
        shell.open(keyboard: true)
        send(ScrollEvents.swipe(.next, at: try body(shell)), to: shell)
        guard let editor = CalculatorSmoke.page(shell)?.editor else { throw NativeSmokeTest.Failure("tab-swipe", "A swipe did not show the Calculator") }
        try require(shell.state.acceptsKeyboard && shell.panel.firstResponder === editor, "Swiping with the keyboard did not put it in the Calculator")
    }

    /// A list that read its own scroll events would swallow the next swipe, and one wider than its view
    /// would keep it.
    private static func checkScrollViews(_ shell: ShellController) throws {
        func walk(_ view: NSView) throws {
            if let scroll = view as? NSScrollView {
                try require(!type(of: scroll).isCompatibleWithResponsiveScrolling, "\(shell.activeTab) has a scroll view that is not a PanelScrollView")
                try require((scroll as? SidewaysScrolling)?.scrollsSideways != true, "\(shell.activeTab) has a scroll view wider than it shows, so swipes over it do nothing")
            }
            try view.subviews.forEach(walk)
        }
        try shell.panel.contentView.map(walk)
    }

    private static func checkHiddenTabs(_ shell: ShellController) throws {
        try hover(shell, tab: "home")
        let strip = shell.shownTabIDs
        guard let index = strip.firstIndex(of: "scheduled"), index > 1, index + 1 < strip.count else { throw NativeSmokeTest.Failure("tab-swipe", "Scheduled tasks is not between two tabs: \(strip)") }
        shell.updateGeneral { $0.setTabVisible("scheduled", false) }
        shell.selectTab(strip[index - 1])
        send(ScrollEvents.swipe(.next, at: try body(shell)), to: shell)
        try require(shell.activeTab == strip[index + 1], "A swipe showed \(shell.activeTab) instead of skipping a hidden tab")
        shell.selectTab("scheduled") // as its shortcut does
        try require(shell.shownTabIDs == strip, "A hidden tab a shortcut opened is not in its place in the strip")
        send(ScrollEvents.swipe(.previous, at: try body(shell)), to: shell)
        try require(shell.activeTab == strip[index - 1] && !shell.shownTabIDs.contains("scheduled"), "A swipe did not leave a hidden tab for its neighbour")
        shell.updateGeneral { $0.setTabVisible("scheduled", true) }
    }

    /// What never switches: a mostly vertical gesture, and a sideways one while something else has the panel.
    private static func checkIgnored(_ shell: ShellController) throws {
        try hover(shell, tab: "home")
        let swipe = { ScrollEvents.swipe(.next, at: try body(shell)) }
        guard let tab = shell.panel.contentView.flatMap({ DebugCommands.views("tab-search", in: $0).first }) else { throw NativeSmokeTest.Failure("tab-swipe", "No tab strip") }
        send(ScrollEvents.gesture(dx: -TabSwipe.threshold * 2, dy: -TabSwipe.threshold * 3, at: center(tab)), to: shell)
        try require(shell.activeTab == "home", "A mostly vertical gesture switched tabs")
        shell.setEditing(true)
        send(try swipe(), to: shell)
        try require(shell.activeTab == "home" && shell.editing, "A swipe in edit mode switched tabs or ended it")
        let late = try swipe()
        send(Array(late.prefix(3)), to: shell)
        shell.setEditing(false)
        send(Array(late.dropFirst(3)), to: shell)
        try require(shell.activeTab == "home", "The rest of a swipe that began in edit mode switched tabs")
        try checkMenu(shell)
        shell.scrolling.followsPages = { false }
        send(try swipe(), to: shell)
        try require(shell.activeTab == "home", "A swipe switched tabs with Swipe between pages off")
        shell.scrolling.followsPages = { true }
        shell.scrolling.buttonHeld = { true }
        send(try swipe(), to: shell)
        try require(shell.activeTab == "home", "A swipe switched tabs with a mouse button held")
        shell.scrolling.buttonHeld = { false }
        shell.fileDragEntered([shell.store.directory.appendingPathComponent("swiped.txt")], at: .zero)
        try require(shell.dropScreen != nil, "The drop screen did not show")
        send(try swipe(), to: shell)
        try require(shell.activeTab == "home" && shell.dropScreen != nil, "A swipe switched tabs under the drop screen")
        shell.endDropScreen()
        // Nothing above is still in the way. The header and the strip itself take swipes too.
        send(ScrollEvents.swipe(.next, at: center(tab)), to: shell)
        try require(shell.activeTab == shell.shownTabIDs[1], "A swipe over the tab strip did not switch")
        shell.close(restoreFocus: false)
        send(ScrollEvents.swipe(.next, at: NSPoint(x: shell.panel.frame.width / 2, y: shell.panel.frame.height / 2)), to: shell)
        try require(!shell.state.expanded && shell.activeTab == shell.shownTabIDs[1], "Sideways scrolling on the collapsed notch did something")
    }

    /// Scrolling made while a menu is open reaches the panel during it or just after it.
    private static func checkMenu(_ shell: ShellController) throws {
        guard let body = shell.currentBody else { return }
        let point = center(body), menu = NSMenu()
        menu.addItem(withTitle: "QNotch", action: nil, keyEquivalent: "")
        var made: [NSEvent] = []
        RunLoop.main.perform(inModes: [.eventTracking]) {
            send(ScrollEvents.swipe(.next, at: point), to: shell)
            made = ScrollEvents.swipe(.next, at: point)
            menu.cancelTrackingWithoutAnimation()
        }
        menu.popUp(positioning: nil, at: NSPoint(x: body.bounds.midX, y: body.bounds.midY), in: body)
        try require(!made.isEmpty, "A menu did not open over the panel")
        try require(shell.activeTab == "home", "A swipe switched tabs under an open menu")
        send(made, to: shell)
        try require(shell.activeTab == "home", "A swipe made while a menu was open switched tabs after it")
    }

    /// Wheel lines have no phases: a held tilt is one swipe until it pauses.
    private static func checkWheel(_ shell: ShellController) throws {
        try hover(shell, tab: "home")
        let strip = shell.shownTabIDs, point = try body(shell), start = ProcessInfo.processInfo.systemUptime
        func tilt(_ time: TimeInterval) { send([ScrollEvents.event(.wheel, dx: -1, precise: false, at: point, time: start + time)].compactMap { $0 }, to: shell) }
        for step in 0..<8 { tilt(Double(step) * 0.15) }
        try require(shell.activeTab == strip[1], "A held tilt wheel showed \(shell.activeTab), not \(strip[1])")
        tilt(8 * 0.15 + 0.3)
        try require(shell.activeTab == strip[2], "A second tilt showed \(shell.activeTab), not \(strip[2])")
        // Held since before the panel opened under it.
        shell.close(restoreFocus: false)
        for step in 0..<3 { tilt(3 + Double(step) * 0.15) }
        shell.open(keyboard: false, recordAction: false, on: shell.activeID)
        tilt(3 + 3 * 0.15)
        try require(shell.state.expanded && shell.activeTab == strip[2], "A tilt held since the collapsed notch showed \(shell.activeTab), not \(strip[2])")
    }

    /// The vertical drift of a sideways gesture never reaches a card that listens to it; a vertical one does.
    private static func checkContent(_ shell: ShellController) throws {
        guard let timer = shell.module(TimerModule.self) else { throw NativeSmokeTest.Failure("tab-swipe", "Timer is not running") }
        try hover(shell, tab: "home")
        if timer.isActive { timer.reset() }
        let duration = timer.countdown.duration
        defer { timer.choose(minutes: Int(duration / 60)) }
        func card() throws -> NSPoint {
            shell.panel.contentView?.layoutSubtreeIfNeeded()
            guard let card = shell.cachedCard("timer"), card.window === shell.panel else { throw NativeSmokeTest.Failure("tab-swipe", "Timer is not on Home") }
            card.scrollToVisible(card.bounds)
            return center(card)
        }
        let far = TabSwipe.threshold * 4
        for follows in [false, true] {
            shell.scrolling.followsPages = { follows }
            send(ScrollEvents.gesture(dx: -far, dy: far * 0.4, at: try card()), to: shell)
            try require(timer.countdown.duration == duration, "The drift of a swipe changed the timer (Swipe between pages \(follows ? "on" : "off"))")
            try require(shell.activeTab == (follows ? shell.shownTabIDs[1] : "home"), "A swipe over the Timer card showed \(shell.activeTab) (Swipe between pages \(follows ? "on" : "off"))")
        }
        shell.selectTab("home")
        send(ScrollEvents.gesture(dx: 5, dy: 36, at: try card()), to: shell)
        try require(Int(timer.countdown.duration - duration) == 3 * 60 && shell.activeTab == "home", "Scrolling over the Timer card moved it from \(Int(duration / 60)) to \(Int(timer.countdown.duration / 60)) minutes, not by 3")
    }

    /// The Calculator's sheets: a swipe switches tabs while they fit, and scrolls them once they don't.
    private static func checkSheetStrip(_ shell: ShellController) throws {
        try hover(shell, tab: "calculator")
        guard let page = CalculatorSmoke.page(shell), let next = TabSwipe.neighbour(of: "calculator", in: shell.shownTabIDs, .next) else { throw NativeSmokeTest.Failure("tab-swipe", "The Calculator did not load, or is the last tab") }
        let workspace = page.workspace, front = workspace.activeID
        page.layoutSubtreeIfNeeded()
        try require(!page.strip.scrollsSideways, "The demo sheets do not fit")
        send(ScrollEvents.swipe(.next, at: center(page.strip)), to: shell)
        try require(shell.activeTab == next, "A swipe over sheets that fit showed \(shell.activeTab), not \(next)")
        shell.selectTab("calculator")
        var added: [UUID] = []
        defer {
            added.forEach { workspace.close($0) }
            workspace.switchTo(front)
        }
        guard let first = workspace.tabs.visible.first?.id else { throw NativeSmokeTest.Failure("tab-swipe", "The Calculator has no sheets") }
        // A new sheet is in front and in view: enough of them push the first one out.
        while page.strip.view(for: first) != nil, added.count < 20, workspace.newSheet() {
            added.append(workspace.activeID)
            page.layoutSubtreeIfNeeded()
        }
        try require(page.strip.scrollsSideways && page.strip.view(for: first) == nil, "\(added.count) more sheets still fit")
        let far = TabSwipe.threshold * 40
        shell.scrolling.followsPages = { false }
        send(ScrollEvents.gesture(dx: far, at: center(page.strip)), to: shell)
        try require(page.strip.view(for: first) != nil, "A sideways gesture did not scroll the overflowing sheets")
        shell.scrolling.followsPages = { true }
        send(ScrollEvents.gesture(dx: far, at: center(page.strip)), to: shell)
        try require(shell.activeTab == "calculator", "A swipe over the end of the overflowing sheets switched tabs")
        send(ScrollEvents.gesture(dx: -far, at: center(page.strip)), to: shell)
        try require(page.strip.view(for: first) == nil && shell.activeTab == "calculator", "A swipe over the overflowing sheets switched tabs or did not scroll them")
    }

    /// Home still scrolls, the first points a gesture is held for included. When it does not, its scroll
    /// view gets the same gesture directly, which tells a panel that loses it from input or a display
    /// that AppKit does not scroll for.
    private static func checkScrolling(_ shell: ShellController, done: @escaping (Error?) -> Void) {
        let distance = 40.0
        do {
            try hover(shell, tab: "home")
            shell.panel.contentView?.layoutSubtreeIfNeeded()
            guard let home = shell.currentBody as? HomeView, let height = home.documentView?.frame.height else { throw NativeSmokeTest.Failure("tab-swipe", "Home did not load") }
            let clip = home.contentView
            clip.scroll(to: .zero)
            try require(height >= clip.bounds.height + distance, "Home has too few cards to scroll")
            // A card that does not listen to scrolling, wholly in view.
            guard let card = SnapshotViews.cardViews(shell).first(where: { id, view in id != "volume" && id != "timer" && clip.bounds.contains(view.convert(view.bounds, to: clip)) })?.value else { throw NativeSmokeTest.Failure("tab-swipe", "No card to scroll over") }
            // The pointer is elsewhere.
            let hold = shell.holdOpen(), point = center(card)
            func finish(_ message: String?) {
                withExtendedLifetime(hold) {}
                done(message.map { NativeSmokeTest.Failure("tab-swipe", $0) })
            }
            scroll(clip, by: distance, at: point, through: shell.panel.sendEvent) { moved in
                guard abs(moved - distance) >= 1 else { return finish(shell.activeTab == "home" ? nil : "Scrolling Home switched to \(shell.activeTab)") }
                scroll(clip, by: distance, at: point, through: home.scrollWheel) { direct in
                    let cause = abs(direct - distance) < 1 ? "the panel does not pass scrolling on"
                        : "AppKit does not scroll for simulated input here, display asleep: \(CGDisplayIsAsleep(CGMainDisplayID()) != 0)"
                    finish("Scrolling Home by \(distance) points moved it \(moved) through the panel and \(direct) with the same events sent to its scroll view: \(cause) (macOS \(ProcessInfo.processInfo.operatingSystemVersionString))")
                }
            }
        } catch { done(error) }
    }

    /// One slow vertical gesture, and how far it has moved `clip` when the fingers lift. AppKit scrolls when the
    /// display refreshes and drops what a gesture has not scrolled by its end, so events on a clock get lost in
    /// a stall, such as the first frame of a panel that just opened. Each one waits for the movement before it
    /// instead, for about 2 seconds of a running main thread: a stall counts as one look.
    private static func scroll(_ clip: NSClipView, by distance: Double, at point: NSPoint, through send: @escaping (NSEvent) -> Void, done: @escaping (Double) -> Void) {
        let points = 2.0
        var sent = 0.0, looks = 0
        func post(_ phase: TabSwipe.Phase, _ dy: Double = 0) {
            ScrollEvents.event(phase, dy: dy, at: point).map(send)
            looks = 0
        }
        func step() {
            let moved = clip.bounds.minY, late = looks > 150
            looks += 1
            // The first points move nothing yet: the panel holds them until the axis shows.
            if sent == points || moved > sent - 0.5 || late {
                guard sent < distance, !late else {
                    post(.ended)
                    return done(moved)
                }
                post(sent == 0 ? .began : .changed, -points)
                sent += points
            }
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.012, execute: step)
        }
        clip.scroll(to: .zero)
        post(.mayBegin)
        step()
    }
}
