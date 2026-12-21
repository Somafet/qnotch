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

    deinit {
        if let insideWatch { CFRunLoopObserverInvalidate(insideWatch) }
    }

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
    func measureWing(_ layout: DisplayLayout?, hidden: Set<String>, peeking: Bool, game: Bool = false) -> Bool {
        let previous = wing
        wing = status.measure(layout, hidden: hidden, peeking: peeking, game: game)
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
        placeParts(layout, expanded: expanded, spring: moving ? style.spring(momentum: velocity != 0) : nil, fades: animated)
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

    /// Where a picture theme's parts reach beyond the collapsed shape; nil without parts, and while they do not show.
    private var partsReach: CGRect?
    /// The game bar or the drop screen shows: no parts.
    var partsHidden = false

    /// The first row's Home cards, and the header's texts, tabs and buttons, laid out. Nil while no part can stand in the panel.
    var panelEdges: (() -> (cards: [CardView], header: [NSView])?)?
    /// Where each part stood inside a card (its left in the panel), kept while it fits there, also the next times the panel opens;
    /// for the theme that showed then (spec/picture-themes.md, Inside a card).
    private var insideAt: [Int?] = []
    private weak var insideTheme: PictureTheme?
    /// The parts' places in the open panel, and the layout, while one stands inside a card.
    private var panelSpots: [CGPoint?] = []
    private var insideLayout: DisplayLayout?
    private var insideWatch: CFRunLoopObserver?

    /// Shows a picture theme's parts on the collapsed notch, or in the open panel (spec/picture-themes.md, Parts and In the
    /// panel). The game bar, the thin line and the drop screen have none.
    func placeParts(_ layout: DisplayLayout, expanded: Bool, spring: (response: CGFloat, dampingRatio: CGFloat)?, fades: Bool) {
        let theme = Palette.pictures
        view.parts.show(theme)
        if theme !== insideTheme { insideAt = []; insideTheme = theme }
        guard let theme, !theme.parts.isEmpty else { partsReach = nil; view.movesTracked = false; watchInside(nil); return }
        let pill = layout.surface(expanded: false, wing: wing)
        partsReach = !expanded && !partsHidden ? PartsView.bounds(theme, pill: pill).map { $0.intersection(layout.frame) } : nil
        view.movesTracked = partsReach.map { !pill.contains($0) } ?? false
        var panel: (rect: CGRect, spots: [CGPoint?])?
        if expanded {
            let rect = view.local(self.rect(layout, expanded: true))
            var spots = [CGPoint?](repeating: nil, count: theme.parts.count)
            if theme.parts.contains(where: { $0.panel != nil }), let found = panelCards(rect) {
                spots = theme.spots(panelWidth: rect.width, cards: found.cards, header: found.header, inside: &insideAt)
            }
            panel = (rect, spots)
            panelSpots = spots
        }
        let inside = expanded && insideAt.indices.contains { insideAt[$0] != nil && panelSpots.indices.contains($0) && panelSpots[$0] != nil }
        watchInside(inside ? layout : nil)
        var openFraction: CGFloat?
        if spring != nil, theme.parts.contains(where: { !$0.onPill }) {
            let height = rect(layout, expanded: true).height
            openFraction = min(1, max(0, (view.visibleShapeBounds.height - pill.height) / max(1, height - pill.height)))
        }
        view.parts.place(pill: view.local(pill), panel: panel, shown: !partsHidden, spring: spring, fades: fades, openFraction: openFraction)
    }

    /// The first row's cards and the header's texts, tabs and buttons, in the panel at `rect`: x from its left side, y down from
    /// its top edge. Nil while no part can stand in the panel.
    private func panelCards(_ rect: CGRect) -> (cards: [CardEdge], header: [CGRect])? {
        guard let edges = panelEdges?() else { return nil }
        let world = view.world
        func place(_ v: NSView, _ r: NSRect) -> CGRect {
            let w = world.convert(r, from: v)
            return CGRect(x: w.minX - rect.minX, y: rect.maxY - w.maxY, width: w.width, height: w.height)
        }
        let cards = edges.cards.map { card in
            let edge = place(card, card.bounds)
            // Only the title's text, not the whole line it may take.
            let title = card.title.map { label in
                let width = min(label.bounds.width, label.intrinsicContentSize.width)
                let x = label.userInterfaceLayoutDirection == .rightToLeft ? label.bounds.width - width : 0
                return place(label, NSRect(x: x, y: 0, width: width, height: label.bounds.height))
            } ?? .null
            return CardEdge(left: edge.minX, right: edge.maxX, top: edge.minY, title: title, bottom: edge.maxY,
                            shows: { [weak card] in card?.shows(place) ?? [] })
        }
        return (cards, edges.header.map { place($0, $0.bounds) })
    }

    /// While a part stands inside a card in the open panel, each pass of the run loop, after AppKit has laid the panel out,
    /// looks whether it still fits there (`checkInside`). Nil: nothing to watch.
    private func watchInside(_ layout: DisplayLayout?) {
        insideLayout = layout
        if layout == nil, let watch = insideWatch {
            CFRunLoopObserverInvalidate(watch)
            insideWatch = nil
        } else if layout != nil, insideWatch == nil {
            let watch = CFRunLoopObserverCreateWithHandler(nil, CFRunLoopActivity.beforeWaiting.rawValue, true, 3_000_000) { [weak self] _, _ in
                self?.checkInside()
            }
            CFRunLoopAddObserver(CFRunLoopGetMain(), watch, .commonModes)
            insideWatch = watch
        }
    }

    /// Whether a part stands inside a card and is watched (for checks).
    var watchesInside: Bool { insideWatch != nil }

    /// Something the card shows would be covered now, or the card moved: the parts look for their places again, at once.
    func checkInside() {
        guard let layout = insideLayout, let theme = Palette.pictures, theme === insideTheme else { return }
        let rect = view.local(self.rect(layout, expanded: true))
        let cards = panelCards(rect)?.cards ?? []
        guard !theme.insideStillFits(panelWidth: rect.width, cards: cards, spots: panelSpots, inside: insideAt) else { return }
        // Committed now: the run loop is about to wait.
        CATransaction.begin()
        moveParts(layout)
        CATransaction.commit()
    }

    /// Something in the open panel moved, came or went: the parts look again where they can stand.
    func moveParts(_ layout: DisplayLayout) {
        guard Palette.pictures?.parts.contains(where: { $0.panel != nil }) == true else { return }
        placeParts(layout, expanded: true, spring: Motion.moves ? NotchSurfaceView.Morph.open.spring(momentum: false) : nil, fades: Motion.fades)
    }

    /// Whether `point` (global) is where the window holds parts that hang out of the collapsed pill.
    func inPartsReach(_ point: CGPoint) -> Bool { partsReach.map { panel.frame.contains(point) && $0.insetBy(dx: -1, dy: -1).contains(point) } ?? false }

    /// Whether `point` (global) is on a visible pixel of a part that hangs out of the collapsed pill.
    func onPart(_ point: CGPoint) -> Bool {
        guard partsReach?.contains(point) == true else { return false }
        return view.parts.covers(view.local(CGRect(origin: point, size: .zero)).origin)
    }

    func setFrame(_ rect: CGRect) {
        // The window holds the parts that hang out of the pill; the shape and the hover target stay the pill's.
        var rect = rect
        if let partsReach, !rect.isEmpty { rect = rect.union(partsReach) }
        if panel.frame != rect {
            panel.disableScreenUpdatesUntilFlush()
            panel.setFrame(rect, display: true)
        }
        view.syncToWindow()
        if !panel.isVisible { panel.orderFrontRegardless() }
    }
}
