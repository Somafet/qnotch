import AppKit
import QNotchMacCore

/// A glass style's still light over the tint (spec/themes.md, Glass: Reflection and Edges): Wash, Highlight and Satin, then
/// the lower bevel. It lives in the tint's masked container, between the tint and the content, under a camera housing's
/// black, so it is clipped to the shape exactly as the tint is. Ordinary source-over only, with colors already bounded by the
/// light cap, so text keeps its contrast whatever is behind. Set up once per change of style, size or display scale: a morph
/// moves the gradients' ends with the shape's own spring, as it moves the tint's. Nothing here runs while idle.
final class GlassReflection {
    let layer = CALayer()
    let wash = CAGradientLayer(), highlight = CAGradientLayer(), satin = CAGradientLayer()
    /// 3 wide along the bottom, inside the shape's clip, so it fades out where the bottom corners rise and is gone where the
    /// outline turns vertical.
    let bevel = CAGradientLayer()
    private(set) var glass: NotchTheme.Glass?
    /// The collapsed surface or a satellite: Wash and Highlight at 1.25 times their alphas.
    private(set) var collapsed = true
    private var band: CGFloat?
    /// Off while the drop screen is up: the bevel stays, the three lights go.
    var showsLight = true {
        didSet { for light in [wash, highlight, satin] { light.isHidden = !showsLight } }
    }

    /// Stops along each falloff: more than the five the contract asks for, so the light shows no bands.
    static let stops = 9

    init() {
        wash.type = .radial
        highlight.type = .radial
        for light in [wash, highlight, satin, bevel] { layer.addSublayer(light) }
    }

    /// `bounds`: the whole region the shape can move in. `band`: the camera housing's strip, nil without one.
    func configure(_ glass: NotchTheme.Glass, bounds: CGRect, band: CGFloat?, scale: CGFloat) {
        self.glass = glass
        self.band = band
        layer.frame = bounds
        for light in [wash, highlight, satin, bevel] {
            light.frame = CGRect(origin: .zero, size: bounds.size)
            light.contentsScale = scale
        }
        layer.contentsScale = scale
        // Wash and Highlight carry their collapsed alphas, the strongest they reach; the open panel shows them through an
        // opacity of 1 / 1.25, which scales the alpha of every stop exactly.
        let radial = Self.locations(from: 0, to: 1)
        wash.colors = Self.falloff(glass.color(.wash), peak: glass.alpha(.wash, collapsed: true), at: radial)
        highlight.colors = Self.falloff(glass.color(.highlight), peak: glass.alpha(.highlight, collapsed: true), at: radial)
        wash.locations = radial.map { NSNumber(value: $0) }
        highlight.locations = wash.locations
        // The satin is a band across its center line: the same falloff to either side.
        let across = Self.locations(from: 0, to: 1)
        satin.colors = across.map { t in
            Palette.color(glass.color(.satin), alpha: CGFloat(glass.alpha(.satin) * NotchTheme.Glass.falloff(abs(2 * t - 1)))).cgColor
        }
        satin.locations = across.map { NSNumber(value: $0) }
        bevel.colors = [Palette.color(glass.bevelColor, alpha: CGFloat(glass.bevelAlpha)).cgColor, Palette.color(glass.bevelColor, alpha: 0).cgColor]
        bevel.locations = [0, 1]
        let boost = Float(collapsed ? 1 : 1 / NotchTheme.Glass.collapsedBoost)
        wash.opacity = boost
        highlight.opacity = boost
    }

    static func locations(from start: Double, to end: Double) -> [Double] {
        (0..<stops).map { start + (end - start) * Double($0) / Double(stops - 1) }
    }

    /// `peak × (1 - smoothstep(r))` at each of `positions`, `r` running from the center (0) to the edge (1).
    static func falloff(_ color: NotchTheme.Color, peak: Double, at positions: [Double]) -> [CGColor] {
        positions.map { Palette.color(color, alpha: CGFloat(peak * NotchTheme.Glass.falloff($0))).cgColor }
    }

    /// The gradients' ends for a shape at `rect`, in the world's coordinates (y up). `w` and `h` are the shape's width and its
    /// height below a camera housing's strip; the spec's points are measured down from that top.
    static func ends(_ rect: CGRect, band: CGFloat?) -> [String: (start: CGPoint, end: CGPoint)] {
        let top = rect.maxY - (band ?? 0), w = max(1, rect.width), h = max(1, top - rect.minY)
        func point(_ x: Double, _ y: Double) -> CGPoint { CGPoint(x: rect.minX + CGFloat(x) * w, y: top - CGFloat(y) * h) }
        var ends: [String: (start: CGPoint, end: CGPoint)] = [:]
        for (name, light) in [("wash", NotchTheme.Glass.Light.wash), ("highlight", .highlight)] {
            guard let shape = NotchTheme.Glass.ellipse(light) else { continue }
            let center = point(shape.x, shape.y)
            // A radial gradient's ellipse: centered on the start, with radii the end's distance from it.
            ends[name] = (center, CGPoint(x: center.x + CGFloat(shape.rx) * w, y: center.y + CGFloat(shape.ry) * h))
        }
        // Across the band, from one edge to the other: the normal points right and down on screen, so right and down here.
        let center = point(NotchTheme.Glass.satinCenter.x, NotchTheme.Glass.satinCenter.y)
        let normal = NotchTheme.Glass.satinNormal, half = CGFloat(NotchTheme.Glass.satinWidth / 2) * w
        let offset = CGPoint(x: CGFloat(normal.x) * half, y: -CGFloat(normal.y) * half)
        ends["satin"] = (CGPoint(x: center.x - offset.x, y: center.y - offset.y), CGPoint(x: center.x + offset.x, y: center.y + offset.y))
        let width = CGFloat(NotchTheme.Glass.bevelWidth)
        ends["bevel"] = (CGPoint(x: rect.midX, y: rect.minY), CGPoint(x: rect.midX, y: rect.minY + width))
        return ends
    }

    /// Follows the shape to `rect`. `collapsed`: the closed surface or a satellite. `animation` makes the shape's own spring for a
    /// key path; nil moves at once.
    func move(to rect: CGRect, collapsed: Bool, animation: ((_ keyPath: String, _ from: Any?, _ to: Any) -> CAAnimation)? = nil) {
        let size = wash.bounds.size
        guard size.width > 0, size.height > 0 else { return }
        func unit(_ point: CGPoint) -> CGPoint { CGPoint(x: point.x / size.width, y: point.y / size.height) }
        let ends = Self.ends(rect, band: band)
        var moves: [(CALayer, String, Any, Any)] = []
        for (name, light) in [("wash", wash), ("highlight", highlight), ("satin", satin), ("bevel", bevel)] {
            guard let end = ends[name] else { continue }
            let shown = light.presentation() ?? light
            let start = unit(end.start), finish = unit(end.end)
            moves += [(light, "startPoint", NSValue(point: shown.startPoint), NSValue(point: start)),
                      (light, "endPoint", NSValue(point: shown.endPoint), NSValue(point: finish))]
            light.startPoint = start
            light.endPoint = finish
        }
        let boost = Float(collapsed ? 1 : 1 / NotchTheme.Glass.collapsedBoost)
        if boost != wash.opacity {
            for light in [wash, highlight] {
                moves.append((light, "opacity", NSNumber(value: (light.presentation() ?? light).opacity), NSNumber(value: boost)))
                light.opacity = boost
            }
        }
        self.collapsed = collapsed
        guard let animation else {
            for light in [wash, highlight, satin, bevel] { light.removeAllAnimations() }
            return
        }
        for (light, key, from, to) in moves { light.add(animation(key, from, to), forKey: key) }
    }
}
