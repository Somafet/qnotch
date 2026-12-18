import AppKit
import QNotchMacCore

/// A glass style's light on the open panel's edge (spec/themes.md, Glass): the rim in place of the outline with its two
/// catchlights, the glow just inside it and the pointer light on the rim. It lives in the outline's layer, so it fades in and out with the outline,
/// and it is set up once per change of style or size: a morph moves its paths and gradient ends with the shape's own
/// spring, and only pointer moves over the open panel move the light. Beside a camera housing all of it stays below the
/// black strip. Nothing here runs while idle.
final class GlassEdges {
    /// Everything, cropped below a camera housing's strip.
    let layer = CALayer()
    /// The rim, its catchlights and then the pointer light, in that order, masked to the 1-wide outline, so they light
    /// nothing else.
    private let rimHolder = CALayer()
    /// The rim's gradient at the rim's alpha.
    let rim = CALayer()
    let rimFill = CAGradientLayer()
    private let rimMask = CAShapeLayer()
    /// At the outline points nearest the top-left and bottom-right corners: over the rim, from `f` at the point to nothing
    /// `R` away, so the rim's color mixes toward the catchlight's and its alpha rises to `a + (1 - a) × f`.
    let upperCatchlight = CAGradientLayer(), lowerCatchlight = CAGradientLayer()
    /// White, from the sheen's peak under the pointer to nothing `pointerReach` away, over the rim after both catchlights
    /// and at its full strength, not the rim's alpha, so it mixes the lit rim toward white. Hidden unless the pointer is
    /// over the open panel and motion is allowed.
    let light = CAGradientLayer()
    /// The glow: the rim's colors at the glow's alpha, faded inward by `steps`, kept inside the shape by `inside`.
    private let glowHolder = CALayer()
    private let inside = CAShapeLayer()
    let glow = CAGradientLayer()
    /// Strokes of the outline 2 to 12 wide, widest first, whose alphas (1/6, 1/5 … 1/2, 1) add up, point by point inward,
    /// to a straight fade from 1 at the outline to nothing 6 inside.
    private let steps = CALayer()
    private let stepLayers: [CAShapeLayer]
    private var band: CGFloat?
    private var full = CGRect.zero
    /// Off while the drop screen is up: the rim and its catchlights stay.
    var showsGlow = true { didSet { glowHolder.isHidden = !showsGlow } }
    private(set) var glass: NotchTheme.Glass?

    init() {
        let count = Int(NotchTheme.Glass.glowWidth)
        stepLayers = (1...count).reversed().map { width in
            let step = CAShapeLayer()
            step.fillColor = nil
            step.lineWidth = CGFloat(width * 2)
            // Over a point `d` inside, the strokes reaching past it are drawn widest first; with an alpha of 1 / half-width
            // each, `1 - (1 - a)…` comes to `(count - floor(d)) / count`.
            step.strokeColor = NSColor(white: 0, alpha: 1 / CGFloat(width)).cgColor
            return step
        }
        layer.masksToBounds = true
        for step in stepLayers { steps.addSublayer(step) }
        glow.mask = steps
        glowHolder.addSublayer(glow)
        inside.fillColor = NSColor.black.cgColor
        glowHolder.mask = inside
        rimMask.fillColor = nil
        rimMask.strokeColor = NSColor.black.cgColor
        rimMask.lineWidth = 1
        rim.allowsGroupOpacity = true
        rim.addSublayer(rimFill)
        for catchlight in [upperCatchlight, lowerCatchlight] { catchlight.type = .radial }
        light.type = .radial
        light.colors = [NSColor.white.cgColor, NSColor.white.withAlphaComponent(0).cgColor]
        light.startPoint = CGPoint(x: 0.5, y: 0.5)
        light.endPoint = CGPoint(x: 1, y: 1)
        light.isHidden = true
        rimHolder.addSublayer(rim)
        rimHolder.addSublayer(upperCatchlight)
        rimHolder.addSublayer(lowerCatchlight)
        // Last, after the catchlights (spec/themes.md, Glass).
        rimHolder.addSublayer(light)
        rimHolder.mask = rimMask
        layer.addSublayer(glowHolder)
        layer.addSublayer(rimHolder)
    }

    /// `bounds`: the region the shape can move in. `band`: the camera housing's strip, nil without one.
    func configure(_ glass: NotchTheme.Glass, bounds: CGRect, band: CGFloat?, scale: CGFloat) {
        self.glass = glass
        self.band = band
        let colors = [glass.rimStart, glass.rimEnd].map { Palette.color($0).cgColor }
        rimFill.colors = colors
        glow.colors = colors
        rim.opacity = Float(glass.rimAlpha)
        glow.opacity = Float(glass.glowAlpha)
        let reach = CGFloat(NotchTheme.Glass.pointerReach)
        light.colors = [NSColor.white.withAlphaComponent(CGFloat(glass.pointerPeak)).cgColor, NSColor.white.withAlphaComponent(0).cgColor]
        light.bounds = CGRect(x: 0, y: 0, width: reach * 2, height: reach * 2)
        // `peak × (1 - d / R)²` from the center to the edge, in short steps.
        let stops = (0..<GlassReflection.stops).map { Double($0) / Double(GlassReflection.stops - 1) }
        for (catchlight, kind) in [(upperCatchlight, NotchTheme.Glass.Catchlight.upper), (lowerCatchlight, .lower)] {
            catchlight.colors = stops.map { r in Palette.color(glass.color(kind), alpha: CGFloat(glass.peak(kind) * (1 - r) * (1 - r))).cgColor }
            catchlight.locations = stops.map { NSNumber(value: $0) }
        }
        full = bounds
        layer.frame = bounds
        let parts = [glowHolder, glow, steps, inside, rimHolder, rim, rimFill, rimMask, upperCatchlight, lowerCatchlight] + stepLayers
        for sublayer in parts { sublayer.frame = CGRect(origin: .zero, size: bounds.size) }
        for sublayer in parts + [layer, light] { sublayer.contentsScale = scale }
    }

    /// The catchlights' centers and reach for a shape at `rect` with `edge` as its outline: the outline points nearest the
    /// top-left corner (below a camera housing's strip) and the bottom-right one, and `R = min(32, 0.5 × h)`.
    static func catchlights(_ rect: CGRect, edge: CGPath, band: CGFloat?) -> (upper: CGPoint, lower: CGPoint, radius: CGFloat) {
        let top = rect.maxY - (band ?? 0)
        let radius = CGFloat(NotchTheme.Glass.catchlightRadius(height: Double(top - rect.minY)))
        return (nearest(on: edge, to: CGPoint(x: rect.minX, y: top)), nearest(on: edge, to: CGPoint(x: rect.maxX, y: rect.minY)), radius)
    }

    /// `points` weighted by `weights`: a point on a Bézier curve.
    private static func blend(_ points: [CGPoint], weights: [CGFloat]) -> CGPoint {
        var x: CGFloat = 0, y: CGFloat = 0
        for (point, weight) in zip(points, weights) {
            x += point.x * weight
            y += point.y * weight
        }
        return CGPoint(x: x, y: y)
    }

    /// The point of `path` nearest `target`, following curves in short straight steps. Called once per change of shape.
    static func nearest(on path: CGPath, to target: CGPoint) -> CGPoint {
        var best = target, distance = CGFloat.greatestFiniteMagnitude
        var start = CGPoint.zero, current = CGPoint.zero
        func consider(_ a: CGPoint, _ b: CGPoint) {
            let dx = b.x - a.x, dy = b.y - a.y, length = dx * dx + dy * dy
            let t = length > 0 ? min(1, max(0, ((target.x - a.x) * dx + (target.y - a.y) * dy) / length)) : 0
            let point = CGPoint(x: a.x + dx * t, y: a.y + dy * t)
            let found = hypot(point.x - target.x, point.y - target.y)
            if found < distance {
                distance = found
                best = point
            }
        }
        func follow(_ point: (CGFloat) -> CGPoint) {
            var previous = current
            for step in 1...16 {
                let next = point(CGFloat(step) / 16)
                consider(previous, next)
                previous = next
            }
        }
        path.applyWithBlock { pointer in
            let element = pointer.pointee, points = element.points
            switch element.type {
            case .moveToPoint:
                start = points[0]
                current = start
            case .addLineToPoint:
                consider(current, points[0])
                current = points[0]
            case .addQuadCurveToPoint:
                let from = current, control = points[0], end = points[1]
                follow { t in Self.blend([from, control, end], weights: [(1 - t) * (1 - t), 2 * (1 - t) * t, t * t]) }
                current = end
            case .addCurveToPoint:
                let from = current, first = points[0], second = points[1], end = points[2]
                follow { t in
                    let u: CGFloat = 1 - t
                    return Self.blend([from, first, second, end], weights: [u * u * u, 3 * u * u * t, 3 * u * t * t, t * t * t])
                }
                current = end
            case .closeSubpath:
                consider(current, start)
                current = start
            @unknown default:
                break
            }
        }
        return best
    }

    /// The rim's gradient runs from the top of the shape's current height (below a camera housing's strip) to its bottom.
    static func ends(_ rect: CGRect, band: CGFloat?) -> (top: CGFloat, bottom: CGFloat) { (rect.maxY - (band ?? 0), rect.minY) }

    /// Follows the shape to `rect`: `shape` is its fill, `edge` its outline. `animation` makes the shape's own spring for a
    /// key path; nil moves at once.
    func move(to rect: CGRect, shape: CGPath, edge: CGPath, from previous: (shape: CGPath?, edge: CGPath?) = (nil, nil),
              animation: ((_ keyPath: String, _ from: Any?, _ to: Any) -> CAAnimation)? = nil) {
        // Above the crop's top a camera housing's strip stays black: no rim, glow or light there. The crop keeps the world's
        // origin, so nothing inside it moves.
        if let band { layer.frame = CGRect(x: 0, y: 0, width: full.width, height: max(0, min(full.height, rect.maxY - band))) }
        let height = max(1, rimFill.bounds.height), ends = Self.ends(rect, band: band)
        let points = [CGPoint(x: 0.5, y: ends.top / height), CGPoint(x: 0.5, y: ends.bottom / height)]
        var moves: [(CALayer, String, Any?, Any)] = []
        let size = rimFill.bounds.size, catchlights = Self.catchlights(rect, edge: edge, band: band)
        for (catchlight, center) in [(upperCatchlight, catchlights.upper), (lowerCatchlight, catchlights.lower)] where size.width > 0 && size.height > 0 {
            let shown = catchlight.presentation() ?? catchlight
            let start = CGPoint(x: center.x / size.width, y: center.y / size.height)
            let end = CGPoint(x: (center.x + catchlights.radius) / size.width, y: (center.y + catchlights.radius) / size.height)
            moves += [(catchlight, "startPoint", NSValue(point: shown.startPoint), NSValue(point: start)),
                      (catchlight, "endPoint", NSValue(point: shown.endPoint), NSValue(point: end))]
            catchlight.startPoint = start
            catchlight.endPoint = end
        }
        for gradient in [rimFill, glow] {
            let shown = gradient.presentation() ?? gradient
            moves += [(gradient, "startPoint", NSValue(point: shown.startPoint), NSValue(point: points[0])),
                      (gradient, "endPoint", NSValue(point: shown.endPoint), NSValue(point: points[1]))]
            gradient.startPoint = points[0]
            gradient.endPoint = points[1]
        }
        moves.append((inside, "path", previous.shape, shape))
        inside.path = shape
        for path in [rimMask] + stepLayers {
            moves.append((path, "path", previous.edge, edge))
            path.path = edge
        }
        guard let animation else {
            for (layer, _, _, _) in moves { layer.removeAllAnimations() }
            return
        }
        for (layer, key, from, to) in moves where from != nil || key != "path" { layer.add(animation(key, from, to), forKey: key) }
    }

    /// Draws the rim and its catchlights into `context`, in the world's coordinates, clipped to the 1-wide outline and below a
    /// camera housing's strip as on screen. For diagnostic pictures only: a view's picture and `render(in:)` leave masked
    /// layers out, so the mask is lifted while this draws and put back. The glow is not drawn.
    func drawRim(in context: CGContext) {
        guard let edge = rimMask.path else { return }
        context.saveGState()
        defer { context.restoreGState() }
        context.clip(to: layer.frame)
        context.addPath(edge)
        context.setLineWidth(rimMask.lineWidth)
        context.replacePathWithStrokedPath()
        context.clip()
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        rimHolder.mask = nil
        rimHolder.render(in: context)
        rimHolder.mask = rimMask
        CATransaction.commit()
    }

    /// Moves the pointer light to `point`, in the surface's world coordinates; nil takes it away at once.
    func light(at point: CGPoint?) {
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        defer { CATransaction.commit() }
        guard let point else {
            light.isHidden = true
            return
        }
        light.position = point
        light.isHidden = false
    }
}

/// The optional glass backdrop (spec/themes.md, Glass): the system's own behind-window material under the tint, clipped to
/// the shape, also while it moves, and kept out of a camera housing's strip. The compositor blurs what is behind; QNotch
/// never captures or reads those pixels, adds no window and draws nothing for it per frame.
///
/// Off unless `QNOTCH_GLASS_BACKDROP=1`. A behind-window material is blurred by the window server, and a layer mask on
/// it (here an animated shape) is not a documented way to shape that blur: `maskImage` is, and it cannot follow the spring.
/// Until a run on a Mac shows the blur clipped exactly to the notch, also mid-morph and beside a camera housing, a
/// rectangle of blur outside the shape is a real risk, so glass is its tint, reflection and edges without it, which the
/// contract allows anywhere. Tests turn it on to check the clip it would have.
final class GlassBackdrop: NSView {
    static var isAvailable = defaultAvailability
    static let defaultAvailability = ProcessInfo.processInfo.environment["QNOTCH_GLASS_BACKDROP"] == "1"

    let effect = NSVisualEffectView()
    let clip = CAShapeLayer()
    private var band: CGFloat?

    override init(frame: NSRect) {
        super.init(frame: frame)
        wantsLayer = true
        // A dark material only darkens and blurs; the tint above it keeps text at the contrast of the color bounds.
        effect.material = .hudWindow
        effect.blendingMode = .behindWindow
        // The notch never becomes key, so an inactive material would be flat gray.
        effect.state = .active
        effect.isEmphasized = false
        effect.appearance = Palette.dark
        effect.autoresizingMask = [.width, .height]
        addSubview(effect)
        clip.fillColor = NSColor.black.cgColor
        layer?.mask = clip
        setAccessibilityElement(false)
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
    override func hitTest(_ point: NSPoint) -> NSView? { nil }

    /// `bounds`: the surface's world. `band`: the camera housing's strip, nil without one.
    func configure(bounds: CGRect, band: CGFloat?, scale: CGFloat) {
        self.band = band
        frame = bounds
        effect.frame = self.bounds
        clip.frame = self.bounds
        clip.contentsScale = scale
    }

    func move(to rect: CGRect, path: CGPath, from previous: CGPath? = nil, animation: ((_ keyPath: String, _ from: Any?, _ to: Any) -> CAAnimation)? = nil) {
        if let band, let world = superview?.bounds {
            // Kept below the strip: the view's origin stays at the world's, so the path needs no offset.
            setFrameSize(NSSize(width: world.width, height: max(0, min(world.height, rect.maxY - band))))
            clip.frame = bounds
        }
        clip.path = path
        guard let animation, let previous else {
            clip.removeAllAnimations()
            return
        }
        clip.add(animation("path", previous, path), forKey: "morph")
    }
}
