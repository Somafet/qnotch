import AppKit
import Quartz
import QNotchMacCore

enum RenderDiagnostics {
    static var drawCount = 0
}

final class NotchPanel: NSPanel {
    /// Hide from screen sharing (spec/screen-capture.md). Every window the notch shows is a
    /// NotchPanel (surface, peek, glance, panel, drop screen, game wings, All displays satellites),
    /// so setting this covers them all, including panels created later. Settings, the tour,
    /// alerts and file dialogs are other window classes and keep the default.
    static var hiddenFromCapture = false {
        didSet {
            guard oldValue != hiddenFromCapture else { return }
            all.allObjects.forEach { $0.applySharing() }
            // The File tray's Quick Look preview, if it was ever opened, follows at once too.
            if QLPreviewPanel.sharedPreviewPanelExists() { QLPreviewPanel.shared()?.sharingType = sharing }
        }
    }
    static var sharing: NSWindow.SharingType { hiddenFromCapture ? .none : .readOnly }
    private static let all = NSHashTable<NotchPanel>.weakObjects()

    override init(contentRect: NSRect, styleMask style: NSWindow.StyleMask, backing backingStoreType: NSWindow.BackingStoreType, defer flag: Bool) {
        super.init(contentRect: contentRect, styleMask: style, backing: backingStoreType, defer: flag)
        Self.all.add(self)
        applySharing()
    }

    private func applySharing() { sharingType = Self.sharing }

    var keyboardAllowed = false
    /// A press at a window point that did not start a drag; true consumes it.
    var clicked: ((NSPoint) -> Bool)?
    /// Sideways drags of a floating notch: whether a press at a window point may start one (the
    /// collapsed notch, or the open panel's empty header), the drag starting, each move and the release.
    var canNudge: ((NSPoint) -> Bool)?
    var nudgeBegan: (() -> Void)?
    var nudged: ((CGFloat) -> Void)?
    var nudgeEnded: ((_ doubleClick: Bool, _ velocity: CGFloat) -> Void)?
    var escaped: (() -> Void)?
    /// Printable keys typed while no text field has focus (type-to-search).
    var typed: ((String) -> Void)?
    /// Scrolling, before the content sees it; true consumes the event.
    var scrolled: ((NSEvent) -> Bool)?
    /// When the last mouse press had been dealt with. A control that follows a drag returns only after it.
    private(set) var pressHandled: TimeInterval = 0
    override var canBecomeKey: Bool { keyboardAllowed }
    override var canBecomeMain: Bool { false }
    // The layout already clamps to the selected display. AppKit's normal window constraint
    // would push a bezel-attached panel back below the menu bar.
    override func constrainFrameRect(_ frameRect: NSRect, to screen: NSScreen?) -> NSRect { frameRect }
    override func sendEvent(_ event: NSEvent) {
        if event.type == .scrollWheel, scrolled?(event) == true { return }
        defer { if [.leftMouseDown, .rightMouseDown, .otherMouseDown].contains(event.type) { pressHandled = ProcessInfo.processInfo.systemUptime } }
        // Consume the opening click so it cannot also hit a newly revealed control.
        if event.type == .leftMouseDown, canNudge?(event.locationInWindow) == true, trackNudge(event) { return }
        if event.type == .leftMouseDown, clicked?(event.locationInWindow) == true { return }
        super.sendEvent(event)
    }
    override func cancelOperation(_ sender: Any?) { escaped?() }

    /// A press that moves 5 points sideways drags the notch; a double-click re-centers it. The
    /// release reports the pointer's sideways speed, so a flick can throw it.
    /// Returns false for a plain click, which then goes on to `clicked` (on the collapsed notch it opens
    /// the panel; on the open panel's header it does nothing).
    private func trackNudge(_ down: NSEvent) -> Bool {
        if down.clickCount == 2 { nudgeEnded?(true, 0); return true }
        let start = NSEvent.mouseLocation
        var dragging = false
        var tracker = VelocityTracker()
        var released = down.timestamp
        while let event = nextEvent(matching: [.leftMouseDragged, .leftMouseUp], until: .distantFuture, inMode: .eventTracking, dequeue: true) {
            let location = NSEvent.mouseLocation
            let dx = location.x - start.x
            if !dragging, abs(dx) > 5 { dragging = true; nudgeBegan?() }
            if dragging { nudged?(dx) }
            if event.type == .leftMouseUp { released = event.timestamp; break }
            tracker.add(location, at: event.timestamp)
        }
        if dragging { nudgeEnded?(false, tracker.velocity(at: released).dx) }
        return dragging
    }
    override func keyDown(with event: NSEvent) {
        let modifiers = event.modifierFlags.intersection([.command, .control, .option])
        if modifiers == .command, event.charactersIgnoringModifiers == "f" { typed?(""); return }
        if modifiers.isEmpty, let characters = event.characters, !characters.isEmpty,
           characters.unicodeScalars.allSatisfy({ !CharacterSet.controlCharacters.contains($0) && !(0xF700...0xF8FF).contains($0.value) }) {
            typed?(characters)
            return
        }
        super.keyDown(with: event)
    }
}

/// Notch outline. With a camera housing, the top corners flare concavely into the bezel and
/// only the bottom corners round; a floating pill rounds all four corners. Every path has the
/// same element structure so Core Animation can morph between sizes: the bottom corners are always
/// cubic curves. `circular` makes them circular arcs, so cards inset in them stay concentric (the
/// open panel, `PanelMetrics`); otherwise their handles reproduce the pill's softer quadratic corner.
enum NotchShape {
    /// Handle length, as a fraction of the radius: a circular quarter arc, or a quadratic corner
    /// (its control point at the corner) raised to a cubic.
    static func handle(circular: Bool) -> CGFloat { circular ? 0.5523 : 2.0 / 3.0 }

    /// The bottom-left and bottom-right corners, from the end of a side to the start of the bottom
    /// edge and back up the other side.
    private static func addBottomLeft(_ path: CGMutablePath, x: CGFloat, y: CGFloat, radius b: CGFloat, handle h: CGFloat) {
        path.addCurve(to: CGPoint(x: x + b, y: y), control1: CGPoint(x: x, y: y + b * (1 - h)), control2: CGPoint(x: x + b * (1 - h), y: y))
    }
    private static func addBottomRight(_ path: CGMutablePath, x: CGFloat, y: CGFloat, radius b: CGFloat, handle h: CGFloat) {
        path.addCurve(to: CGPoint(x: x, y: y + b), control1: CGPoint(x: x - b * (1 - h), y: y), control2: CGPoint(x: x, y: y + b * (1 - h)))
    }

    static func path(_ rect: CGRect, integrated: Bool, top: CGFloat, bottom: CGFloat, circular: Bool = false) -> CGPath {
        let flare = integrated ? DisplayLayout.flare : 0
        let x0 = rect.minX + flare, x1 = rect.maxX - flare
        let width = max(0, x1 - x0)
        let b = max(0, min(bottom, width / 2, rect.height / 2))
        let k = max(0, min(integrated ? flare : top, width / 2 - 0.01, rect.height - b))
        let path = CGMutablePath()
        path.move(to: integrated ? CGPoint(x: rect.minX, y: rect.maxY) : CGPoint(x: x0 + k, y: rect.maxY))
        path.addQuadCurve(to: CGPoint(x: x0, y: rect.maxY - k), control: CGPoint(x: x0, y: rect.maxY))
        let h = handle(circular: circular)
        path.addLine(to: CGPoint(x: x0, y: rect.minY + b))
        addBottomLeft(path, x: x0, y: rect.minY, radius: b, handle: h)
        path.addLine(to: CGPoint(x: x1 - b, y: rect.minY))
        addBottomRight(path, x: x1, y: rect.minY, radius: b, handle: h)
        path.addLine(to: CGPoint(x: x1, y: rect.maxY - k))
        path.addQuadCurve(to: integrated ? CGPoint(x: rect.maxX, y: rect.maxY) : CGPoint(x: x1 - k, y: rect.maxY),
                          control: CGPoint(x: x1, y: rect.maxY))
        path.closeSubpath()
        return path
    }

    /// Hairline just inside the silhouette: up the sides and bottom, and (with a camera housing) around
    /// each top shoulder flare to where the shape meets the top edge. A floating pill's outline is the
    /// closed rounded rectangle.
    static func outline(_ rect: CGRect, integrated: Bool, top: CGFloat, bottom: CGFloat, circular: Bool = false) -> CGPath {
        let inner = integrated ? CGRect(x: rect.minX + 0.5, y: rect.minY + 0.5, width: rect.width - 1, height: rect.height - 0.5)
                               : rect.insetBy(dx: 0.5, dy: 0.5)
        let flare = integrated ? DisplayLayout.flare : 0
        let x0 = inner.minX + flare, x1 = inner.maxX - flare
        let width = max(0, x1 - x0)
        let b = max(0, min(bottom - 0.5, width / 2, inner.height / 2))
        let k = max(0, min(integrated ? flare : top - 0.5, inner.height - b))
        let path = CGMutablePath()
        if integrated { path.move(to: CGPoint(x: inner.minX, y: inner.maxY)) }
        else { path.move(to: CGPoint(x: x0, y: inner.maxY - k)) }
        if integrated { path.addQuadCurve(to: CGPoint(x: x0, y: inner.maxY - k), control: CGPoint(x: x0, y: inner.maxY)) }
        // Inset by half the hairline with the radius shrunk to match, so a circular outline stays
        // concentric with the fill.
        let h = handle(circular: circular)
        path.addLine(to: CGPoint(x: x0, y: inner.minY + b))
        addBottomLeft(path, x: x0, y: inner.minY, radius: b, handle: h)
        path.addLine(to: CGPoint(x: x1 - b, y: inner.minY))
        addBottomRight(path, x: x1, y: inner.minY, radius: b, handle: h)
        path.addLine(to: CGPoint(x: x1, y: inner.maxY - k))
        if integrated {
            path.addQuadCurve(to: CGPoint(x: inner.maxX, y: inner.maxY), control: CGPoint(x: x1, y: inner.maxY))
        } else {
            path.addQuadCurve(to: CGPoint(x: x1 - k, y: inner.maxY), control: CGPoint(x: x1, y: inner.maxY))
            path.addLine(to: CGPoint(x: x0 + k, y: inner.maxY))
            path.addQuadCurve(to: CGPoint(x: x0, y: inner.maxY - k), control: CGPoint(x: x0, y: inner.maxY))
        }
        return path
    }
}

/// A view whose backing layer is a shape layer, so it stacks with sibling views normally.
final class ShapeView: NSView {
    var shape: CAShapeLayer { layer as! CAShapeLayer }
    override init(frame: NSRect) {
        super.init(frame: frame)
        wantsLayer = true
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
    override func makeBackingLayer() -> CALayer { CAShapeLayer() }
    override var wantsUpdateLayer: Bool { true }
    override func updateLayer() {}
    override func hitTest(_ point: NSPoint) -> NSView? { nil }
}

/// Root of the notch window. Status and panel content live in `world`, whose coordinates are
/// fixed to the display rather than to the window, so the window can grow for a morph and shrink
/// afterwards without moving anything on screen. Nothing here runs while idle.
final class NotchSurfaceView: NSView {
    var entered: (() -> Void)?
    var exited: (() -> Void)?
    /// File drags, registered by the shell only while a drop source exists. The surface is the
    /// window's only drag destination; points are in window coordinates. Each returns the
    /// operation to show (copy only over an enabled drop-screen tile).
    var fileDragEntered: (([URL], NSPoint) -> NSDragOperation)?
    var fileDragUpdated: ((NSPoint) -> NSDragOperation)?
    /// The drag left the window or was cancelled.
    var fileDragExited: (() -> Void)?
    var filesDropped: (([URL], NSPoint) -> Bool)?
    var fileDragEnded: (() -> Void)?
    /// A press by assistive technology; nil offers none.
    var pressed: (() -> Void)?
    let world = NSView()
    private let backdrop = ShapeView()
    private let outline = ShapeView()
    private let clip = CAShapeLayer()
    private var tracking: NSTrackingArea?
    private var generation = 0
    /// Global rectangle covered by `world`.
    private(set) var worldRect = CGRect.zero
    /// Global rectangle of the settled (or currently targeted) shape.
    private(set) var shapeRect = CGRect.zero
    private(set) var integrated = false
    private(set) var band: CGFloat = 0
    private(set) var isMorphing = false

    override init(frame: NSRect) {
        super.init(frame: frame)
        wantsLayer = true
        world.wantsLayer = true
        addSubview(world)
        backdrop.shape.fillColor = Palette.surface.cgColor
        outline.shape.fillColor = nil
        outline.shape.strokeColor = Palette.strokeStrong.cgColor
        outline.shape.lineWidth = 1
        outline.shape.opacity = 0
        clip.fillColor = NSColor.black.cgColor
        world.addSubview(backdrop)
        world.addSubview(outline)
        setAccessibilityElement(false)
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    override var wantsUpdateLayer: Bool { true }
    override func updateLayer() { RenderDiagnostics.drawCount += 1 }

    override func updateTrackingAreas() {
        if let tracking { removeTrackingArea(tracking) }
        let area = NSTrackingArea(rect: .zero, options: [.mouseEnteredAndExited, .activeAlways, .inVisibleRect], owner: self)
        tracking = area
        addTrackingArea(area)
        super.updateTrackingAreas()
    }
    override func mouseEntered(with event: NSEvent) { entered?() }
    override func mouseExited(with event: NSEvent) { exited?() }

    override func accessibilityPerformPress() -> Bool {
        guard let pressed else { return false }
        pressed()
        return true
    }
    override func isAccessibilitySelectorAllowed(_ selector: Selector) -> Bool {
        selector == #selector(accessibilityPerformPress) ? pressed != nil : super.isAccessibilitySelectorAllowed(selector)
    }

    // MARK: File drops

    func acceptFiles(_ accept: Bool) {
        if accept { registerForDraggedTypes([.fileURL]) } else { unregisterDraggedTypes() }
    }

    private func fileURLs(_ info: NSDraggingInfo) -> [URL] {
        (info.draggingPasteboard.readObjects(forClasses: [NSURL.self], options: [.urlReadingFileURLsOnly: true]) as? [URL]) ?? []
    }

    override func draggingEntered(_ sender: NSDraggingInfo) -> NSDragOperation {
        let urls = fileURLs(sender)
        guard !urls.isEmpty else { return [] }
        return fileDragEntered?(urls, sender.draggingLocation) ?? []
    }
    override func draggingUpdated(_ sender: NSDraggingInfo) -> NSDragOperation { fileDragUpdated?(sender.draggingLocation) ?? [] }
    override func draggingExited(_ sender: NSDraggingInfo?) { fileDragExited?() }
    override func prepareForDragOperation(_ sender: NSDraggingInfo) -> Bool { fileDragUpdated?(sender.draggingLocation) == .copy }
    override func performDragOperation(_ sender: NSDraggingInfo) -> Bool {
        let urls = fileURLs(sender)
        return !urls.isEmpty && filesDropped?(urls, sender.draggingLocation) == true
    }
    override func draggingEnded(_ sender: NSDraggingInfo) { fileDragEnded?() }

    /// Sets the region content can occupy (the expanded surface plus room for a spring overshoot).
    func configure(world rect: CGRect, integrated: Bool, band: CGFloat) {
        worldRect = rect
        self.integrated = integrated
        self.band = band
        let bounds = CGRect(origin: .zero, size: rect.size)
        world.setFrameSize(rect.size)
        backdrop.frame = bounds
        outline.frame = bounds
        clip.frame = bounds
        syncToWindow()
    }

    /// Keeps world content fixed on screen after the window frame changes.
    func syncToWindow() {
        guard let window else { return }
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        world.setFrameOrigin(NSPoint(x: worldRect.minX - window.frame.minX, y: worldRect.minY - window.frame.minY))
        CATransaction.commit()
    }

    func local(_ global: CGRect) -> CGRect { global.offsetBy(dx: -worldRect.minX, dy: -worldRect.minY) }

    /// Adds `view` to the world (if needed) at a global rectangle.
    func place(_ view: NSView, at global: CGRect, above: NSView? = nil) {
        if view.superview !== world { world.addSubview(view, positioned: .above, relativeTo: above ?? outline) }
        view.frame = local(global).integral
    }

    /// Current on-screen bounds of the shape, including an in-flight morph.
    var visibleShapeBounds: CGRect {
        guard let path = backdrop.shape.presentation()?.path ?? backdrop.shape.path else { return shapeRect }
        return path.boundingBoxOfPath.offsetBy(dx: worldRect.minX, dy: worldRect.minY)
    }

    /// Why the surface changes shape, which picks its spring. Only a released drag (with momentum)
    /// and opening (the Dynamic Island's lively growth) bounce; changes nobody gestured settle.
    enum Morph {
        case none, open, close, status, hover, release

        /// Response (seconds) and damping ratio; `momentum` when a gesture handed over velocity.
        func spring(momentum: Bool) -> (response: CGFloat, dampingRatio: CGFloat) {
            switch self {
            case .open: return (0.38, 0.8)
            case .close: return (0.3, 1)
            case .hover: return (0.2, 1)
            case .release: return (0.35, momentum ? 0.8 : 1)
            case .none, .status: return (0.35, 1)
            }
        }
    }

    /// Morphs to `rect` from the shape on screen, so a reversal mid-flight never jumps. `velocity`:
    /// the gesture's speed in Core Animation's spring units (`Fluid.relativeVelocity`). With reduced
    /// motion the shape changes at once.
    func morph(to rect: CGRect, bottom: CGFloat, top: CGFloat, circular: Bool = false, outlined: Bool, style: Morph, velocity: CGFloat = 0,
               completion: @escaping () -> Void) {
        generation += 1
        let token = generation
        shapeRect = rect
        let target = local(rect)
        let shapePath = NotchShape.path(target, integrated: integrated, top: top, bottom: bottom, circular: circular)
        let edgePath = NotchShape.outline(target, integrated: integrated, top: top, bottom: bottom, circular: circular)
        let fromShape = backdrop.shape.presentation()?.path ?? backdrop.shape.path
        let fromEdge = outline.shape.presentation()?.path ?? outline.shape.path
        let fromOpacity = outline.shape.presentation()?.opacity ?? outline.shape.opacity
        let animated = style != .none && Motion.moves && fromShape != nil
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        backdrop.shape.path = shapePath
        clip.path = shapePath
        outline.shape.path = edgePath
        outline.shape.opacity = outlined ? 1 : 0
        if animated {
            isMorphing = true
            CATransaction.setCompletionBlock { [weak self] in
                guard let self, self.generation == token else { return }
                self.isMorphing = false
                self.world.layer?.mask = nil
                completion()
            }
        }
        if animated {
            world.layer?.mask = clip
            let parameters = style.spring(momentum: velocity != 0)
            func animation(from: Any?, to: Any) -> CAAnimation {
                let spring = Motion.spring("path", response: parameters.response, dampingRatio: parameters.dampingRatio, velocity: velocity)
                spring.fromValue = from
                spring.toValue = to
                return spring
            }
            backdrop.shape.add(animation(from: fromShape, to: shapePath), forKey: "morph")
            clip.add(animation(from: fromShape, to: shapePath), forKey: "morph")
            if let fromEdge { outline.shape.add(animation(from: fromEdge, to: edgePath), forKey: "morph") }
            let fade = CABasicAnimation(keyPath: "opacity")
            fade.fromValue = fromOpacity
            fade.toValue = outlined ? 1 : 0
            fade.duration = outlined ? 0.3 : 0.16
            outline.shape.add(fade, forKey: "fade")
        } else {
            for layer in [backdrop.shape, outline.shape, clip] { layer.removeAllAnimations() }
            world.layer?.mask = nil
            isMorphing = false
        }
        CATransaction.commit()
        if !animated { completion() }
    }
}
