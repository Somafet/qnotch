import AppKit
import QNotchMacCore

/// The notch on one display: its window, the shape drawn in it, its status, the hover swell and
/// dwell, and giving way to the menu bar. Its owner decides what hovering does and what opens; a
/// layout is passed in, never kept, because it follows the display and a drag.
final class NotchSurface {
    static let attachedLevel = NSWindow.Level(rawValue: NSWindow.Level.statusBar.rawValue + 1)

    let panel = NotchPanel(contentRect: .zero, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
    let view = NotchSurfaceView()
    let status = StatusStrip()
    /// Width of each status wing beside the camera, or the floating pill's content width.
    private(set) var wing: CGFloat = 0
    /// The pointer rests on the collapsed notch (see `rect`).
    var hovering = false
    private(set) var dwellTask: DispatchWorkItem?
    private(set) var menuBarRevealed = false

    init() {
        panel.isFloatingPanel = true
        panel.hidesOnDeactivate = false
        panel.becomesKeyOnlyIfNeeded = false
        panel.level = .floating
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary]
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = false
        panel.isMovable = false
        panel.acceptsMouseMovedEvents = true
        panel.isReleasedWhenClosed = false
        panel.appearance = Palette.dark
        panel.title = "QNotch"
        panel.contentView = view
        view.setAccessibilityElement(true)
        view.setAccessibilityRole(.group)
    }

    /// The settled surface: the layout's, swollen a little while the pointer rests on the collapsed
    /// notch, so hovering answers at once, before the hover delay opens the panel.
    func rect(_ layout: DisplayLayout, expanded: Bool, swollen: Bool? = nil) -> CGRect {
        let rect = layout.surface(expanded: expanded, wing: wing)
        guard swollen ?? hovering, !expanded, Motion.moves else { return rect }
        // Attached to the bezel it grows sideways and down; a floating pill grows all round.
        let swell: CGFloat = 2
        return layout.integratesTopBand ? CGRect(x: rect.minX - swell, y: rect.minY - swell, width: rect.width + swell * 2, height: rect.height + swell)
                                              : rect.insetBy(dx: -swell, dy: -swell / 2)
    }

    // MARK: Hover and the menu bar

    func dwell(milliseconds: Int, _ rested: @escaping () -> Void) {
        let task = DispatchWorkItem(block: rested)
        dwellTask = task
        DispatchQueue.main.asyncAfter(deadline: .now() + .milliseconds(milliseconds), execute: task)
    }

    func cancelDwell() { dwellTask?.cancel() }

    func updateMenuBarAccess(at point: CGPoint, layout: DisplayLayout, expanded: Bool) {
        guard layout.integratesTopBand else { return }
        let band = CGRect(x: layout.frame.minX, y: layout.frame.maxY - layout.topBandHeight,
                          width: layout.frame.width, height: layout.topBandHeight)
        let reveal = band.containsPointer(point) && (menuBarRevealed || !rect(layout, expanded: expanded).containsPointer(point))
        guard reveal != menuBarRevealed else { return }
        menuBarRevealed = reveal
        if reveal {
            cancelDwell()
            hovering = false
        }
        panel.level = reveal ? .floating : Self.attachedLevel
    }

    // MARK: Status

    /// Whether the wing changed.
    func measureWing(_ layout: DisplayLayout?, hidden: Set<String>, peeking: Bool) -> Bool {
        let previous = wing
        wing = status.measure(layout, hidden: hidden, peeking: peeking)
        return wing != previous
    }

    func layoutStatus(_ layout: DisplayLayout, expanded: Bool, peeking: Bool) {
        status.place(on: view, layout: layout, wing: wing, expanded: expanded, peeking: peeking)
    }

    // MARK: Shape

    /// Attaches to the display's edge. `world`: see `NotchSurfaceView.configure`.
    func configure(_ layout: DisplayLayout, world: CGRect) {
        view.configure(world: world, integrated: layout.integratesTopBand, band: layout.topBandHeight, housing: layout.integratesCameraHousing)
        menuBarRevealed = false
        panel.level = layout.integratesTopBand ? Self.attachedLevel : .floating
    }

    /// Whether arriving content fades in. With reduced motion nothing else does: the shape changes at
    /// once. A keyboard shortcut opens and closes at once.
    func animates(_ style: NotchSurfaceView.Morph) -> Bool {
        style != .none && Motion.fades && panel.isVisible && !Motion.instant
    }

    /// Morphs to the settled surface. While moving, the window temporarily covers both shapes
    /// plus overshoot room; `settled` returns it to the exact surface.
    func morph(_ layout: DisplayLayout, expanded: Bool, peeking: Bool, style: NotchSurfaceView.Morph, velocity: CGFloat,
               settled: @escaping () -> Void) {
        let target = rect(layout, expanded: expanded)
        let animated = animates(style)
        let moving = animated && Motion.moves
        let integrated = layout.integratesTopBand
        var window = target
        if moving {
            let visible = view.visibleShapeBounds
            window = visible.union(target)
            if velocity != 0 {
                // A thrown pill can overshoot its spot; keep the whole flight inside the window.
                let spring = style.spring(momentum: true)
                let reach = Fluid.springExtent(from: visible.midX, to: target.midX, velocity: velocity * (target.midX - visible.midX),
                                               response: spring.response, dampingRatio: spring.dampingRatio)
                window = window.union(target.offsetBy(dx: reach.lowerBound - target.midX, dy: 0))
                    .union(target.offsetBy(dx: reach.upperBound - target.midX, dy: 0))
            }
            // The hover swell is critically damped and never overshoots. Padding it would leave a
            // transparent band under the notch that still takes the pointer and its clicks.
            if style != .hover { window = window.insetBy(dx: -28, dy: -28) }
            window = window.intersection(layout.frame)
        }
        setFrame(window)
        let wasHidden = status.pill.isHidden
        layoutStatus(layout, expanded: expanded, peeking: peeking)
        if animated, !integrated, wasHidden, !status.pill.isHidden { Motion.enter(status.pill, delay: 0.1, duration: 0.24) }
        view.morph(to: target, bottom: Self.bottomRadius(layout, expanded: expanded), top: expanded ? 20 : 16, circular: expanded, outlined: expanded, style: moving ? style : .none,
                   velocity: velocity, completion: settled)
    }

    private static func bottomRadius(_ layout: DisplayLayout, expanded: Bool) -> CGFloat {
        expanded ? PanelMetrics.bottomRadius : layout.integratesTopBand ? 11 : 16
    }

    /// Draws the collapsed notch as `shape` at once, where another window drew it.
    func take(_ shape: CGRect, layout: DisplayLayout, expanded: Bool, peeking: Bool) {
        setFrame(shape)
        layoutStatus(layout, expanded: expanded, peeking: peeking)
        view.morph(to: shape, bottom: Self.bottomRadius(layout, expanded: false), top: 16, outlined: false, style: .none) {}
    }

    func setFrame(_ rect: CGRect) {
        if panel.frame != rect {
            panel.disableScreenUpdatesUntilFlush()
            panel.setFrame(rect, display: true)
        }
        view.syncToWindow()
        if !panel.isVisible { panel.orderFrontRegardless() }
    }
}
