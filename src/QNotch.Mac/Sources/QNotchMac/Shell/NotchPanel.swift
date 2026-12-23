import AppKit
import Quartz
import QNotchMacCore

enum RenderDiagnostics {
    static var drawCount = 0
}

/// A control with the system's focus ring, which the notch draws itself while a style is selected.
protocol StyledFocus: NSView {
    var focusRadius: CGFloat { get }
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

    // MARK: Focus in a style's colors

    private let focusRing = CALayer()
    /// The field editor serves every field, so it gets macOS's own selection color back with Default.
    private var systemSelection: [NSAttributedString.Key: Any]?

    @discardableResult override func makeFirstResponder(_ responder: NSResponder?) -> Bool {
        let made = super.makeFirstResponder(responder)
        colorFocus()
        return made
    }
    override func becomeKey() { super.becomeKey(); colorFocus() }
    override func resignKey() { super.resignKey(); colorFocus() }

    /// macOS draws the focus ring and selected text in the system accent color, which a style does not change (spec/themes.md).
    private func colorFocus() {
        focusRing.removeFromSuperlayer()
        if let text = firstResponder as? NSTextView {
            if Palette.isStyled {
                if text.isFieldEditor, systemSelection == nil { systemSelection = text.selectedTextAttributes }
                text.selectedTextAttributes[.backgroundColor] = Palette.textSelection
            } else if text.isFieldEditor, let system = systemSelection {
                text.selectedTextAttributes = system
                systemSelection = nil
            }
        }
        guard Palette.isStyled, isKeyWindow, let view = firstResponder as? StyledFocus, let layer = view.layer else { return }
        view.focusRingType = .none
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        focusRing.frame = layer.bounds.insetBy(dx: -3, dy: -3)
        focusRing.autoresizingMask = [.layerWidthSizable, .layerHeightSizable]
        focusRing.cornerRadius = view.focusRadius + 3
        focusRing.cornerCurve = layer.cornerCurve
        focusRing.borderWidth = 2
        focusRing.borderColor = Palette.accent.cgColor
        layer.addSublayer(focusRing)
        CATransaction.commit()
    }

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
    /// A picture theme's parts, over everything of the notch and outside its shape (spec/picture-themes.md, Parts).
    let parts = PartsView()
    private let backdrop = ShapeView()
    private let outline = ShapeView()
    private let clip = CAShapeLayer()
    /// The selected style's background; nil with Default, whose flat fill is the backdrop's own.
    private(set) var gradient: SurfaceGradient?
    /// A glass style's rim, glow and pointer light, in the outline's layer; nil without glass (spec/themes.md, Glass).
    private(set) var edges: GlassEdges?
    /// A glass style's blurred backdrop under the tint; nil without glass, with Reduce transparency or Increase contrast.
    private(set) var glassBackdrop: GlassBackdrop?
    /// Liquid Glass: macOS's own glass in place of the fill, gradient and outline; nil while another style shows.
    private(set) var liquidBackdrop: LiquidBackdrop?
    /// The light or dark Liquid Glass is drawn in, when it changes (LiquidBackdrop).
    var liquidToneChanged: ((LiquidGlass.Tone) -> Void)?
    /// The light or dark this surface's Liquid Glass is drawn in; nil without one, or while it has not started in the tone
    /// it is to start in.
    var liquidShown: LiquidGlass.Tone? {
        guard let liquidBackdrop, liquidBackdrop.given == LiquidBackdrop.startTone else { return nil }
        return liquidBackdrop.shown
    }
    /// The bottom corners' radius of the shape as it was last set.
    private var bottomRadius: CGFloat = 11
    /// The outline's flat color; nil while a glass rim takes its place.
    var outlineColor: CGColor? { outline.shape.strokeColor }
    /// The shape's fill and outline as they are set, in the world's coordinates.
    var shapePath: CGPath? { backdrop.shape.path }
    var edgePath: CGPath? { outline.shape.path }
    /// Whether the outline shows: the open panel. Only then does glass light its edge.
    private(set) var outlined = false
    /// The drop screen is up: glass keeps its tint, rim and bevel, with no reflection, glow or pointer light
    /// (spec/themes.md, Fallbacks and limits: Elsewhere).
    var quietsLight = false {
        didSet {
            guard oldValue != quietsLight else { return }
            quietLight()
            refreshLight()
        }
    }

    private func quietLight() {
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        gradient?.reflection?.showsLight = !quietsLight
        edges?.showsGlow = !quietsLight
        CATransaction.commit()
    }
    private var tracking: NSTrackingArea?
    /// Pointer moves over the open panel, for the glass pointer light only.
    private var lightTracking: NSTrackingArea?
    private lazy var lightOwner = PointerLightTracker(surface: self)
    private var generation = 0
    /// Global rectangle covered by `world`.
    private(set) var worldRect = CGRect.zero
    /// Global rectangle of the settled (or currently targeted) shape.
    private(set) var shapeRect = CGRect.zero
    private(set) var integrated = false
    private(set) var band: CGFloat = 0
    /// The band is beside a camera housing, so it stays black.
    private(set) var housing = false
    private(set) var isMorphing = false

    override init(frame: NSRect) {
        super.init(frame: frame)
        wantsLayer = true
        world.wantsLayer = true
        addSubview(world)
        addSubview(parts)
        outline.shape.fillColor = nil
        outline.shape.lineWidth = 1
        outline.shape.opacity = 0
        clip.fillColor = NSColor.black.cgColor
        world.addSubview(backdrop)
        world.addSubview(outline)
        setAccessibilityElement(false)
        applyStyle()
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    override var wantsUpdateLayer: Bool { true }
    override func updateLayer() { RenderDiagnostics.drawCount += 1 }

    /// Pointer moves over the window are reported while a picture theme's parts hang out of the pill: where they are
    /// transparent, the pointer goes through to what is under them. Otherwise nothing follows them.
    var movesTracked = false {
        didSet { if oldValue != movesTracked { updateTrackingAreas() } }
    }
    var moved: (() -> Void)?

    override func mouseMoved(with event: NSEvent) { moved?() }

    override func updateTrackingAreas() {
        if let tracking { removeTrackingArea(tracking) }
        let area = NSTrackingArea(rect: .zero, options: movesTracked ? [.mouseEnteredAndExited, .mouseMoved, .activeAlways, .inVisibleRect]
                                                                    : [.mouseEnteredAndExited, .activeAlways, .inVisibleRect], owner: self)
        tracking = area
        addTrackingArea(area)
        refreshLight()
        super.updateTrackingAreas()
    }

    // MARK: Glass pointer light

    /// The pointer light is on: glass with sheen, the open panel, and motion allowed (spec/themes.md, Glass).
    var lightsPointer: Bool { outlined && !quietsLight && edges != nil && (edges?.glass?.sheen ?? 0) > 0 && Motion.enabled }

    /// Follows pointer moves only while the light is on; otherwise nothing tracks them and the light is gone.
    func refreshLight() {
        let wanted = lightsPointer
        guard wanted != (lightTracking != nil) else { return }
        if let lightTracking {
            removeTrackingArea(lightTracking)
            self.lightTracking = nil
            edges?.light(at: nil)
            return
        }
        // AppKit coalesces mouse moves, so the light moves at most once per frame.
        let area = NSTrackingArea(rect: .zero, options: [.mouseMoved, .mouseEnteredAndExited, .activeAlways, .inVisibleRect], owner: lightOwner)
        lightTracking = area
        addTrackingArea(area)
        if let window, window.frame.contains(NSEvent.mouseLocation) { pointerMoved(to: window.convertPoint(fromScreen: NSEvent.mouseLocation)) }
    }

    /// `point`: in window coordinates; nil when the pointer left the panel.
    func pointerMoved(to point: NSPoint?) {
        guard lightsPointer, let point else { edges?.light(at: nil); return }
        edges?.light(at: world.convert(point, from: nil))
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
    func configure(world rect: CGRect, integrated: Bool, band: CGFloat, housing: Bool = false) {
        worldRect = rect
        self.integrated = integrated
        self.band = band
        self.housing = housing
        let bounds = CGRect(origin: .zero, size: rect.size)
        world.setFrameSize(rect.size)
        parts.setFrameSize(rect.size)
        backdrop.frame = bounds
        outline.frame = bounds
        clip.frame = bounds
        applyStyle()
        syncToWindow()
    }

    /// The window can stay covered through a theme or display rebuild. Retain the visibility on
    /// the surface so a replacement pool cannot start a ripple while the old one was hidden.
    var showsPoolMotion = true {
        didSet { gradient?.pool?.visible = showsPoolMotion }
    }

    /// Colors the shape with the selected style (spec/themes.md), at once.
    func applyStyle() {
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        defer {
            CATransaction.commit()
            refreshLight()
        }
        window?.appearance = Palette.appearance
        if applyLiquid() { return }
        let glass = Palette.glass
        // Glass draws its rim in place of the outline.
        outline.shape.strokeColor = glass == nil ? Palette.outline.cgColor : nil
        applyGlass(glass)
        guard let theme = Palette.style else {
            backdrop.shape.fillColor = Palette.surface.cgColor
            gradient?.pool?.visible = false
            gradient?.layer.removeFromSuperlayer()
            gradient = nil
            return
        }
        let gradient = self.gradient ?? SurfaceGradient()
        if self.gradient == nil {
            self.gradient = gradient
            backdrop.shape.fillColor = nil
            backdrop.shape.addSublayer(gradient.layer)
        }
        gradient.configure(theme, glass: glass, bounds: backdrop.bounds, band: housing ? band : nil, scale: window?.backingScaleFactor ?? 2)
        gradient.pool?.visible = showsPoolMotion
        gradient.pool?.set(parts.states?.level)
        if let path = backdrop.shape.path { gradient.move(to: local(shapeRect), path: path, collapsed: !outlined) }
        quietLight()
    }

    /// Liquid Glass, when it shows (spec/themes.md, Liquid Glass (macOS)): the system's glass is the whole background, with no
    /// fill, gradient, outline or glass edges of the notch's own. Returns whether it shows.
    private func applyLiquid() -> Bool {
        guard Palette.liquid != nil, LiquidBackdrop.isAvailable else {
            liquidBackdrop?.removeFromSuperview()
            liquidBackdrop = nil
            return false
        }
        outline.shape.strokeColor = nil
        applyGlass(nil)
        gradient?.pool?.visible = false
        gradient?.layer.removeFromSuperlayer()
        gradient = nil
        backdrop.shape.fillColor = nil
        let view = liquidBackdrop ?? LiquidBackdrop()
        if liquidBackdrop == nil {
            liquidBackdrop = view
            view.toneChanged = { [weak self] tone in self?.liquidToneChanged?(tone) }
            world.addSubview(view, positioned: .below, relativeTo: backdrop)
        }
        view.configure(bounds: backdrop.frame, band: housing ? band : nil, integrated: integrated, scale: window?.backingScaleFactor ?? 2)
        if let path = backdrop.shape.path { view.move(to: local(shapeRect), path: path, radius: bottomRadius) }
        return true
    }

    /// The glass edges and backdrop for `glass`, or none (spec/themes.md, Glass). Set up once per change, like the gradient.
    private func applyGlass(_ glass: NotchTheme.Glass?) {
        let scale = window?.backingScaleFactor ?? 2, strip = housing ? band : nil
        if let glass {
            let edges = self.edges ?? GlassEdges()
            if self.edges == nil {
                self.edges = edges
                outline.shape.addSublayer(edges.layer)
            }
            edges.configure(glass, bounds: outline.bounds, band: strip, scale: scale)
            if let shape = backdrop.shape.path, let edge = outline.shape.path { edges.move(to: local(shapeRect), shape: shape, edge: edge) }
        } else {
            edges?.layer.removeFromSuperlayer()
            edges = nil
        }
        // Less transparency: no backdrop, and the tint at 100.
        if glass != nil, GlassBackdrop.isAvailable, !DisplayOptions.reduceTransparency {
            let view = glassBackdrop ?? GlassBackdrop()
            if glassBackdrop == nil {
                glassBackdrop = view
                world.addSubview(view, positioned: .below, relativeTo: backdrop)
            }
            view.configure(bounds: backdrop.frame, band: strip, scale: scale)
            if let shape = backdrop.shape.path { view.move(to: local(shapeRect), path: shape) }
        } else {
            glassBackdrop?.removeFromSuperview()
            glassBackdrop = nil
        }
    }

    override func viewDidChangeBackingProperties() {
        super.viewDidChangeBackingProperties()
        if gradient != nil || liquidBackdrop != nil { applyStyle() }
    }

    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        window?.appearance = Palette.appearance
    }

    /// The one flat color of the background behind `view`, for what covers something on it.
    static func background(behind view: NSView) -> NSColor {
        var ancestor = view.superview
        while let next = ancestor, !(next is NotchSurfaceView) { ancestor = next.superview }
        guard let theme = Palette.style, let surface = ancestor as? NotchSurfaceView else { return Palette.surface }
        let ends = SurfaceGradient.ends(surface.local(surface.shapeRect), band: surface.housing ? surface.band : nil)
        let y = surface.world.convert(NSPoint(x: 0, y: view.bounds.midY), from: view).y
        return Palette.color(theme.top.mix(theme.bottom, Double(min(1, max(0, (ends.top - y) / (ends.top - ends.bottom))))))
    }

    /// Keeps world content fixed on screen after the window frame changes.
    func syncToWindow() {
        guard let window else { return }
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        world.setFrameOrigin(NSPoint(x: worldRect.minX - window.frame.minX, y: worldRect.minY - window.frame.minY))
        parts.setFrameOrigin(world.frame.origin)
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
            case .open: return Motion.openingSpring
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
        bottomRadius = bottom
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
        self.outlined = outlined
        if animated {
            isMorphing = true
            CATransaction.setCompletionBlock { [weak self] in
                guard let self, self.generation == token else { return }
                self.isMorphing = false
                self.world.layer?.mask = nil
                self.liquidBackdrop?.settle(target, radius: bottom)
                completion()
            }
        }
        if animated {
            world.layer?.mask = clip
            let parameters = style.spring(momentum: velocity != 0)
            func animation(_ keyPath: String = "path", from: Any?, to: Any) -> CAAnimation {
                let spring = Motion.spring(keyPath, response: parameters.response, dampingRatio: parameters.dampingRatio, velocity: velocity)
                spring.fromValue = from
                spring.toValue = to
                return spring
            }
            backdrop.shape.add(animation(from: fromShape, to: shapePath), forKey: "morph")
            clip.add(animation(from: fromShape, to: shapePath), forKey: "morph")
            gradient?.move(to: target, path: shapePath, collapsed: !outlined, from: fromShape) { animation($0, from: $1, to: $2) }
            edges?.move(to: target, shape: shapePath, edge: edgePath, from: (fromShape, fromEdge)) { animation($0, from: $1, to: $2) }
            glassBackdrop?.move(to: target, path: shapePath, from: fromShape) { animation($0, from: $1, to: $2) }
            liquidBackdrop?.move(to: target, path: shapePath, radius: bottom, from: fromShape) { animation($0, from: $1, to: $2) }
            if let fromEdge { outline.shape.add(animation(from: fromEdge, to: edgePath), forKey: "morph") }
            let fade = CABasicAnimation(keyPath: "opacity")
            fade.fromValue = fromOpacity
            fade.toValue = outlined ? 1 : 0
            fade.duration = outlined ? 0.3 : 0.16
            outline.shape.add(fade, forKey: "fade")
        } else {
            for layer in [backdrop.shape, outline.shape, clip] { layer.removeAllAnimations() }
            gradient?.move(to: target, path: shapePath, collapsed: !outlined)
            edges?.move(to: target, shape: shapePath, edge: edgePath)
            glassBackdrop?.move(to: target, path: shapePath)
            liquidBackdrop?.move(to: target, path: shapePath, radius: bottom)
            world.layer?.mask = nil
            isMorphing = false
        }
        CATransaction.commit()
        refreshLight()
        if !animated { completion() }
    }
}

/// Receives the pointer light's tracking events, so the surface's own enter and leave stay the shell's.
private final class PointerLightTracker: NSResponder {
    private weak var surface: NotchSurfaceView?
    init(surface: NotchSurfaceView) {
        self.surface = surface
        super.init()
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
    override func mouseEntered(with event: NSEvent) { surface?.pointerMoved(to: event.locationInWindow) }
    override func mouseMoved(with event: NSEvent) { surface?.pointerMoved(to: event.locationInWindow) }
    override func mouseExited(with event: NSEvent) { surface?.pointerMoved(to: nil) }
}
