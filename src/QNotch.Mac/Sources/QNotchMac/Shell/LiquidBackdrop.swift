import AppKit
import QNotchMacCore

/// Liquid Glass under the notch (spec/themes.md, Liquid Glass (macOS)): macOS's own glass material, one piece for the
/// surface and the open panel. QNotch captures nothing: the compositor bends and blurs what is behind the window, and
/// nothing here runs while the notch rests.
///
/// The glass has one corner radius, so its own rounded rectangle is set to the settled shape, its top edge out of sight
/// above the display or under the camera housing's strip. A mask in the notch's own path keeps it exactly within the
/// shape, also while that morphs: then the glass is as large as both shapes together and only the mask moves with the
/// shape's spring, and it takes the new shape's rectangle when the morph has settled.
///
/// Light or dark: the glass starts in the tone it is given (the menu bar's), and macOS may turn it to the other by itself
/// for what is behind it. Its empty content view wears the tone the glass is drawn in, and `toneChanged` passes it on, so
/// the notch's text can follow the glass.
final class LiquidBackdrop: NSView {
    /// Whether this Mac has the material: macOS 26 or later, in a build made with the macOS 26 SDK (Xcode 26, Swift 6.2). A build
    /// made with an older Xcode leaves the glass out and behaves as on macOS 15.
    static var isAvailable: Bool {
        #if compiler(>=6.2)
        if #available(macOS 26, *) { return true }
        #endif
        return false
    }

    /// The tone every glass starts in: the menu bar's (ShellController).
    static var startTone: LiquidGlass.Tone = .dark
    /// The tone the glass shows in now, when it differs from the last one reported.
    var toneChanged: ((LiquidGlass.Tone) -> Void)?
    private let clip = CAShapeLayer()
    /// The opaque black level with a camera housing, above the glass.
    private let strip = CALayer()
    /// Over the glass, under the notch's content: a little more of the glass's own tone, so text reads on small glass too
    /// (spec/themes.md, Readable (macOS)).
    private let dim = CALayer()
    static let dimAlpha: CGFloat = 0.12
    /// `NSGlassEffectView` on macOS 26, made by the first `configure`; nil before.
    private(set) var glass: NSView?
    /// The glass's empty content, which wears the tone the glass is drawn in.
    private var content: ToneView?
    /// The tone `glass` was given.
    private(set) var given: LiquidGlass.Tone?
    private var reported: LiquidGlass.Tone?
    private var band: CGFloat?
    private var integrated = false

    override init(frame: NSRect) {
        super.init(frame: frame)
        wantsLayer = true
        strip.backgroundColor = NSColor.black.cgColor
        strip.zPosition = 2
        layer?.addSublayer(strip)
        dim.zPosition = 1
        layer?.addSublayer(dim)
        clip.fillColor = NSColor.black.cgColor
        layer?.mask = clip
        setAccessibilityElement(false)
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
    override func hitTest(_ point: NSPoint) -> NSView? { nil }

    /// The tone the glass is drawn in now; nil before it has one.
    var shown: LiquidGlass.Tone? { content.map { LiquidGlass.Tone(appearanceName: $0.effectiveAppearance.name.rawValue) } }

    /// `bounds`: the surface's world. `band`: the camera housing's strip, nil without one. `integrated`: the notch reaches the
    /// top of the display. The glass starts in `startTone`.
    func configure(bounds: CGRect, band: CGFloat?, integrated: Bool, scale: CGFloat) {
        self.band = band
        self.integrated = integrated
        if given != Self.startTone { makeGlass(Self.startTone) }
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        frame = bounds
        clip.frame = self.bounds
        dim.frame = self.bounds
        clip.contentsScale = scale
        strip.contentsScale = scale
        strip.isHidden = band == nil
        CATransaction.commit()
    }

    /// A new glass that starts in `tone`. One whose appearance is changed after it was shown can go on drawing the tone it
    /// had (seen on macOS 26.3), so each tone it is given gets a glass of its own, with its appearance set before it shows.
    private func makeGlass(_ tone: LiquidGlass.Tone) {
        #if compiler(>=6.2)
        guard #available(macOS 26, *) else { return }
        let previous = glass as? NSGlassEffectView
        previous?.removeFromSuperview()
        let glass = NSGlassEffectView()
        glass.appearance = NSAppearance(named: tone == .dark ? .darkAqua : .aqua)
        glass.style = .regular
        // The notch's content is drawn above, in the surface's world; the glass's own content only tells its tone.
        let content = ToneView()
        content.changed = { [weak self] in self?.report() }
        glass.contentView = content
        if let previous {
            glass.frame = previous.frame
            glass.cornerRadius = previous.cornerRadius
        }
        addSubview(glass)
        self.glass = glass
        self.content = content
        given = tone
        reported = nil
        DispatchQueue.main.async { [weak self] in self?.report() }
        #endif
    }

    private func report() {
        guard let shown, shown != reported else { return }
        reported = shown
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        dim.backgroundColor = NSColor(white: shown == .dark ? 0 : 1, alpha: Self.dimAlpha).cgColor
        CATransaction.commit()
        toneChanged?(shown)
    }

    /// Follows the shape to `rect` (in the world's coordinates) with its `path` and the bottom corners' `radius`. `previous`
    /// and `animation`: the shape's own spring, as for the other layers; nil moves at once.
    func move(to rect: CGRect, path: CGPath, radius: CGFloat, from previous: CGPath? = nil,
              animation: ((_ keyPath: String, _ from: Any?, _ to: Any) -> CAAnimation)? = nil) {
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        defer { CATransaction.commit() }
        if let band { strip.frame = CGRect(x: 0, y: rect.maxY - band, width: bounds.width, height: band + 1) }
        clip.path = path
        guard let animation, let previous else {
            clip.removeAllAnimations()
            settle(rect, radius: radius)
            return
        }
        // While the shape moves, the glass covers where it comes from and where it goes; the mask does the moving.
        settle(rect.union(previous.boundingBoxOfPath), radius: radius)
        clip.add(animation("path", previous, path), forKey: "morph")
    }

    /// The glass's own rectangle for a settled shape at `rect`.
    func settle(_ rect: CGRect, radius: CGFloat) {
        guard let glass else { return }
        let flare = integrated ? DisplayLayout.flare : 0
        // The top corners are out of sight: above the display, or under the housing's black.
        let lift = integrated ? radius + 2 : 0
        let frame = CGRect(x: rect.minX + flare, y: rect.minY, width: max(0, rect.width - flare * 2), height: rect.height + lift).integral
        #if compiler(>=6.2)
        if #available(macOS 26, *), let glass = glass as? NSGlassEffectView {
            if glass.cornerRadius != radius { glass.cornerRadius = radius }
        }
        #endif
        if glass.frame != frame { glass.frame = frame }
    }
}

/// The glass's empty content view: macOS gives it the appearance the glass is drawn in.
private final class ToneView: NSView {
    var changed: (() -> Void)?
    override func hitTest(_ point: NSPoint) -> NSView? { nil }
    override func viewDidChangeEffectiveAppearance() {
        super.viewDidChangeEffectiveAppearance()
        // After AppKit has finished passing the appearance down.
        DispatchQueue.main.async { [weak self] in self?.changed?() }
    }
}

/// The menu bar's light or dark, which Liquid Glass starts in (spec/themes.md, Liquid Glass (macOS)). macOS picks it from what
/// is under the menu bar and gives it to the status items there; QNotch reads it from its own menu-bar item. While the icon is
/// hidden there is nothing to read, and the glass starts dark. Nothing is captured, and nothing is asked while it does not
/// change.
final class MenuBarTone {
    /// The status button of QNotch's menu-bar item while it shows (MenuBarController).
    static weak var iconButton: NSStatusBarButton? { didSet { if oldValue !== iconButton { all.allObjects.forEach { $0.follow() } } } }
    private static let all = NSHashTable<MenuBarTone>.weakObjects()
    /// For development runs: the tone to start in whatever the menu bar says. `QNOTCH_LIQUID_TONE` is `light` or `dark`.
    static var override: LiquidGlass.Tone? = {
        switch ProcessInfo.processInfo.environment["QNOTCH_LIQUID_TONE"] {
        case "light": return .light
        case "dark": return .dark
        default: return nil
        }
    }()

    private var observation: NSKeyValueObservation?
    private let changed: (LiquidGlass.Tone) -> Void
    private(set) var tone: LiquidGlass.Tone

    init(changed: @escaping (LiquidGlass.Tone) -> Void) {
        self.changed = changed
        tone = Self.override ?? .dark
        Self.all.add(self)
        follow()
        // The first answer is the tone the glass starts in; only later ones are changes.
        tone = current
    }

    deinit { observation?.invalidate() }

    private func follow() {
        observation?.invalidate()
        observation = nil
        if Self.override == nil, let button = Self.iconButton {
            observation = button.observe(\.effectiveAppearance, options: [.new]) { [weak self] _, _ in
                DispatchQueue.main.async { self?.report() }
            }
        }
        report()
    }

    /// What the menu bar says now: dark without an icon to ask.
    private var current: LiquidGlass.Tone {
        if let override = Self.override { return override }
        return Self.iconButton.map { LiquidGlass.Tone(appearanceName: $0.effectiveAppearance.name.rawValue) } ?? .dark
    }

    private func report() {
        let next = current
        guard next != tone else { return }
        tone = next
        changed(next)
    }

    /// Reads the tone again now: macOS may have changed it without saying so.
    func refresh() { report() }
}
