import AppKit
import QNotchMacCore

/// A style's background in the notch's shape (spec/themes.md, How the values are used). It exists only while a style is
/// selected and is set up once per change: a morph moves the gradient's two ends with the shape's own spring, so it follows
/// the surface's height without anything being drawn again.
final class SurfaceGradient {
    /// Below a camera housing, its black turns into the style's top color within this height.
    static let housingFade: CGFloat = 24

    let layer = CALayer()
    let fill = CAGradientLayer()
    /// The opaque black beside and just below a camera housing; hidden on other displays.
    let housing = CAGradientLayer()
    /// A glass style's reflection and lower bevel, over the tint and under the housing's black; nil without glass.
    private(set) var reflection: GlassReflection?
    private(set) var pool: PictureLevel?
    private let mask = CAShapeLayer()
    private var band: CGFloat?

    init() {
        layer.addSublayer(fill)
        layer.addSublayer(housing)
        mask.fillColor = NSColor.black.cgColor
        layer.mask = mask
        housing.colors = [NSColor.black, .black, NSColor.black.withAlphaComponent(0)].map(\.cgColor)
        housing.startPoint = CGPoint(x: 0.5, y: 1)
        housing.endPoint = CGPoint(x: 0.5, y: 0)
    }

    /// `bounds`: the whole region the shape can move in. `band`: the camera housing's height, nil without one. `glass`: the
    /// light to draw over the tint, nil for a flat style and wherever glass draws as its version 1 values.
    func configure(_ theme: NotchTheme, glass: NotchTheme.Glass? = nil, bounds: CGRect, band: CGFloat?, scale: CGFloat) {
        self.band = band
        // Nothing shows through when the system asks for less transparency, nor behind glass with more contrast.
        let opacity = Palette.opacity(theme)
        fill.colors = [theme.top, theme.bottom].map { Palette.color($0, alpha: CGFloat(opacity) / 100).cgColor }
        for layer in [layer, fill, mask] { layer.frame = bounds }
        mask.contentsScale = scale
        housing.isHidden = band == nil
        if let band { housing.locations = [0, NSNumber(value: band / (band + Self.housingFade)), 1] }
        pool?.visible = false
        pool?.fill.removeFromSuperlayer()
        pool = nil
        if let colors = theme.pictures?.level, !DisplayOptions.increaseContrast {
            let pool = PictureLevel(colors, scale: scale)
            // A camera's wings must show the reading too. The physical cutout is already reserved.
            pool.mask = mask
            layer.addSublayer(pool.fill)
            self.pool = pool
        }
        if let glass {
            let reflection = self.reflection ?? GlassReflection()
            if self.reflection == nil {
                self.reflection = reflection
                layer.insertSublayer(reflection.layer, above: fill)
            }
            reflection.configure(glass, bounds: CGRect(origin: .zero, size: bounds.size), band: band, scale: scale)
        } else {
            reflection?.layer.removeFromSuperlayer()
            reflection = nil
        }
    }

    /// The heights of `top` and `bottom` for a shape at `rect`. Beside a camera housing the gradient begins where the black ends;
    /// a collapsed notch is all black, and its ends wait just apart below it.
    static func ends(_ rect: CGRect, band: CGFloat?) -> (top: CGFloat, bottom: CGFloat) {
        let top = band.map { rect.maxY - $0 - housingFade } ?? rect.maxY
        return (top, min(rect.minY, top - 1))
    }

    /// Follows the shape to `rect`. `collapsed`: the closed surface or a satellite, whose reflection is a little stronger.
    /// `animation` makes the shape's own spring for a key path; nil moves at once.
    func move(to rect: CGRect, path: CGPath, collapsed: Bool = true, from previous: CGPath? = nil,
              animation: ((_ keyPath: String, _ from: Any?, _ to: Any) -> CAAnimation)? = nil) {
        let height = max(1, fill.bounds.height), ends = Self.ends(rect, band: band)
        let shown = fill.presentation() ?? fill
        let moves = [("startPoint", shown.startPoint, CGPoint(x: 0.5, y: ends.top / height)), ("endPoint", shown.endPoint, CGPoint(x: 0.5, y: ends.bottom / height))]
        fill.startPoint = moves[0].2
        fill.endPoint = moves[1].2
        mask.path = path
        if let band { housing.frame = CGRect(x: 0, y: rect.maxY - band - Self.housingFade, width: fill.bounds.width, height: band + Self.housingFade) }
        reflection?.move(to: rect, collapsed: collapsed, animation: animation)
        guard let animation else {
            fill.removeAllAnimations()
            mask.removeAllAnimations()
            pool?.move(to: rect, expanded: !collapsed)
            return
        }
        for (key, from, to) in moves { fill.add(animation(key, NSValue(point: from), NSValue(point: to)), forKey: key) }
        mask.add(animation("path", previous, path), forKey: "morph")
        pool?.move(to: rect, expanded: !collapsed, from: previous?.boundingBoxOfPath)
    }
}
