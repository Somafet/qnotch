import AppKit
import QNotchMacCore

/// The collapsed notch on a display other than the active one (spec/all-displays.md): its own status,
/// hover feedback, menu-bar yielding and spot, and nothing of the panel. Opening it asks the shell,
/// whose real window takes its place.
final class Satellite {
    let displayID: UInt32
    /// `pill-<n>`, n being the display's 1-based place among the connected ones.
    private(set) var id = ""
    private let notch = NotchSurface()
    private unowned let shell: ShellController
    private var layout: DisplayLayout
    private var dragFiles: [URL] = []
    private var nudgeStart: CGFloat?

    var panel: NotchPanel { notch.panel }
    var surface: NotchSurfaceView { notch.view }
    var status: StatusStrip { notch.status }
    var menuBarRevealed: Bool { notch.menuBarRevealed }
    var settledFrame: CGRect { notch.rect(layout, expanded: false) }

    /// `cover`: the window still drawing the notch here, which stays in front.
    init(shell: ShellController, displayID: UInt32, layout: DisplayLayout, under cover: NSWindow? = nil) {
        self.shell = shell
        self.displayID = displayID
        self.layout = layout
        surface.parts.states = shell.pillStates
        // Appears and goes in one frame.
        panel.animationBehavior = .none
        if let cover { panel.order(.below, relativeTo: cover.windowNumber) }
        surface.entered = { [weak self] in self?.pointerEntered() }
        surface.exited = { [weak self] in self?.pointerLeft() }
        surface.pressed = { [weak self] in self?.press() }
        surface.fileDragEntered = { [weak self] files, _ in self?.dragged(files); return [] }
        surface.fileDragUpdated = { [weak self] _ in self.map { $0.dragged($0.dragFiles) }; return [] }
        surface.acceptFiles(!shell.registries.dropSources.items.isEmpty)
        panel.clicked = { [weak self] _ in
            guard let self else { return false }
            self.shell.satellitePressed(self, segment: self.segmentID(at: NSEvent.mouseLocation))
            return true
        }
        panel.scrolled = { [weak self] event in self?.shell.scrolling.ignore(event); return false }
        panel.canNudge = { [weak self] _ in self?.layout.integratesCameraHousing == false }
        panel.nudged = { [weak self] dx in self?.nudge(by: dx) }
        panel.nudgeEnded = { [weak self] doubleClick, velocity in self?.endNudge(center: doubleClick, velocity: velocity) }
        if let peek = shell.peekLine, shell.peekShown { status.buildPeek(peek) }
        build()
        update(layout: layout)
    }

    func segmentID(at point: NSPoint) -> String? { shell.peekShown ? nil : status.segmentID(at: panel.convertPoint(fromScreen: point)) }

    func press() { shell.satellitePressed(self, segment: nil) }

    private func build() {
        status.build(shell.registries.segments, opacity: 1) { [weak self] id in
            guard let self else { return }
            self.shell.satellitePressed(self, segment: id)
        }
        status.stateLine?.show(shell.pillStates)
    }

    func buildStatus() {
        build()
        measure()
        present(.none)
    }

    /// Re-places everything: the display's geometry, the order of displays or a setting changed. No animation.
    func update(layout: DisplayLayout) {
        self.layout = layout
        id = "pill-\((NSScreen.screens.firstIndex { ShellController.displayID($0) == displayID } ?? 0) + 1)"
        surface.identifier = NSUserInterfaceItemIdentifier(id)
        surface.setAccessibilityLabel(shell.surfaceLabel)
        // Spans the display where the notch can be dragged sideways.
        let rect = layout.surface(expanded: false)
        notch.configure(layout, world: CGRect(x: layout.frame.minX - 40, y: rect.minY - 40, width: layout.frame.width + 80, height: rect.height + 80))
        measure()
        present(.none)
        hidden = false
        panel.alphaValue = 1
        updatePoolVisibility()
        panel.ignoresMouseEvents = false
    }

    func updatePoolVisibility() {
        surface.showsPoolMotion = !hidden && shell.allowsPoolMotion && panel.occlusionState.contains(.visible)
    }

    func segmentsChanged() {
        if measure() { present(.status) } else { notch.layoutStatus(layout, expanded: false, peeking: shell.peekShown) }
    }

    @discardableResult
    private func measure() -> Bool { notch.measureWing(layout, hidden: shell.hiddenSegmentOwners, peeking: shell.peekShown) }

    /// The display is missing and may come back.
    private(set) var hidden = false
    func hide() {
        hidden = true
        surface.showsPoolMotion = false
        notch.cancelDwell()
        panel.alphaValue = 0
        panel.ignoresMouseEvents = true
    }

    /// Covered by the real window: takes no input, and goes once that window has drawn.
    func retire() {
        surface.showsPoolMotion = false
        notch.cancelDwell()
        panel.ignoresMouseEvents = true
        surface.entered = nil
        surface.exited = nil
        surface.setAccessibilityElement(false)
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.1) { self.remove() }
    }

    func remove() {
        surface.showsPoolMotion = false
        surface.parts.show(nil)
        notch.cancelDwell()
        panel.orderOut(nil)
    }

    private func present(_ style: NotchSurfaceView.Morph, velocity: CGFloat = 0) {
        notch.morph(layout, expanded: false, peeking: shell.peekShown, style: style, velocity: velocity) { [weak self] in self?.settle() }
    }

    private func settle() {
        notch.setFrame(settledFrame)
        // The pointer may have come or gone with the window's padding, without an event.
        let onNotch = onNotch(NSEvent.mouseLocation)
        if notch.hovering, !onNotch { setHovering(false) } else if !notch.hovering, onNotch, nudgeStart == nil { pointerEntered() }
    }

    // MARK: Pointer

    private func onNotch(_ point: NSPoint) -> Bool { notch.rect(layout, expanded: false, swollen: true).containsPointer(point) }

    private func setHovering(_ value: Bool) {
        guard notch.hovering != value else { return }
        notch.hovering = value
        if Motion.moves { present(.hover) }
    }

    private func pointerEntered() {
        guard !notch.menuBarRevealed, onNotch(NSEvent.mouseLocation) else { return }
        setHovering(true)
        notch.cancelDwell()
        guard !shell.general.openOnClick else { return }
        notch.dwell(milliseconds: shell.general.hoverDelayMs) { [weak self] in
            // A held press is dragging the notch; opening would take its window away.
            guard let self, NSEvent.pressedMouseButtons == 0, self.settledFrame.containsPointer(NSEvent.mouseLocation) else { return }
            self.shell.satelliteDwelled(self, at: NSEvent.mouseLocation)
        }
    }

    private func pointerLeft() {
        notch.cancelDwell()
        if !onNotch(NSEvent.mouseLocation) { setHovering(false) }
    }

    func updateMenuBarAccess(at point: NSPoint) { notch.updateMenuBarAccess(at: point, layout: layout, expanded: false) }

    private func dragged(_ files: [URL]) {
        dragFiles = files
        guard onNotch(NSEvent.mouseLocation) else { return }
        shell.satelliteDragged(self, files: files)
    }

    // MARK: Nudge (as on the active display)

    private func nudge(by dx: CGFloat) {
        notch.cancelDwell()
        let start = nudgeStart ?? layout.offset
        nudgeStart = start
        layout.offset = layout.dragged(offset: start + dx, width: layout.surface(expanded: false, wing: notch.wing).width)
        layout.edgeStretch = 8
        present(.none)
    }

    private func endNudge(center: Bool, velocity: CGFloat) {
        Analytics.withSurface("ui") { Analytics.record("shell", "move_notch") }
        let current = layout.offset
        layout.offset = center ? 0 : layout.snapped(offset: current, width: layout.surface(expanded: false, wing: notch.wing).width, velocity: velocity)
        layout.edgeStretch = 0
        nudgeStart = nil
        shell.setPillOffset(layout.offset, on: displayID)
        present(.release, velocity: center ? 0 : Fluid.relativeVelocity(velocity, from: current, to: layout.offset))
    }
}
