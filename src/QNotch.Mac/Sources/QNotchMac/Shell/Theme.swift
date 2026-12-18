import AppKit
import QNotchMacCore

/// The notch surface is always dark, like the hardware it extends. Values mirror the Windows dark
/// palette (Theme.Dark.xaml) so both apps read as one product; the accent follows the macOS accent.
/// A style (spec/themes.md) replaces the colors in `Colors` and nothing else.
enum Palette {
    static func hex(_ text: String) -> NSColor? {
        guard let value = UInt32(text.dropFirst(), radix: 16), text.count == 7 else { return nil }
        return rgb(value)
    }
    static func rgb(_ hex: UInt32, alpha: CGFloat = 1) -> NSColor {
        NSColor(srgbRed: CGFloat(hex >> 16 & 0xFF) / 255, green: CGFloat(hex >> 8 & 0xFF) / 255,
                blue: CGFloat(hex & 0xFF) / 255, alpha: alpha)
    }
    static func color(_ color: NotchTheme.Color, alpha: CGFloat = 1) -> NSColor {
        rgb(UInt32(color.red << 16 | color.green << 8 | color.blue), alpha: alpha)
    }

    /// The colors a style brings, derived once per change.
    private struct Colors {
        var surface = rgb(0x0B0B0D)
        var card = rgb(0x17171C)
        /// Pop-ups, notices and result cards: solid, above the cards.
        var raised = rgb(0x222228)
        var stroke = NSColor(white: 1, alpha: 0.10)
        var strokeStrong = NSColor(white: 1, alpha: 0.16)
        /// The open panel's own outline.
        var outline = NSColor(white: 1, alpha: 0.16)
        /// Nil follows the Accent color setting.
        var accent: NSColor?, accentHover: NSColor?
        /// A glass style's accent, lifted until it reads on the glass (spec/themes.md, Readable light); nil for a flat style.
        var glassAccent: NSColor?, glassAccentHover: NSColor?
        /// A glass style's inset card outline, top and bottom; nil for a flat style.
        var inset: (top: NSColor, bottom: NSColor)?

        static let standard = Colors()
        init() {}
        init(_ theme: NotchTheme) {
            surface = Palette.color(theme.top)
            card = Palette.color(theme.card)
            raised = card
            stroke = Palette.color(theme.border)
            strokeStrong = Palette.color(theme.border.mix(.white, 0.12))
            outline = stroke
            accent = Palette.color(theme.accent)
            accentHover = Palette.color(theme.accent.mix(.white, 0.18))
            if let lifted = theme.glassAccent {
                glassAccent = Palette.color(lifted)
                glassAccentHover = Palette.color(lifted.mix(.white, 0.18))
            }
            inset = theme.insetOutline.map { (Palette.color($0.top), Palette.color($0.bottom)) }
        }
    }

    /// The selected style; nil is Default. Views take their colors as they are built, so the shell, which sets this, builds
    /// them again.
    static var style: NotchTheme? { didSet { styled = style.map(Colors.init) } }
    private static var styled: Colors?
    private static var colors: Colors { isPlain ? .standard : styled ?? .standard }
    /// Whether the colors now come from a style.
    static var isStyled: Bool { !isPlain && styled != nil }

    /// Inside `plain`: colors are Default's whatever the style is.
    private(set) static var isPlain = false
    /// For what a style does not cover: Settings, the welcome tour and exported pictures.
    static func plain<Value>(_ body: () throws -> Value) rethrows -> Value {
        let was = isPlain
        isPlain = true
        defer { isPlain = was }
        return try body()
    }

    static var surface: NSColor { colors.surface }
    static var card: NSColor { colors.card }
    static var raised: NSColor { colors.raised }
    static var stroke: NSColor { colors.stroke }
    static var strokeStrong: NSColor { colors.strokeStrong }
    /// With Increase contrast a glass style draws as its version 1 values, with this outline in the strong border.
    static var outline: NSColor { isStyled && style?.glass != nil && DisplayOptions.increaseContrast ? colors.strokeStrong : colors.outline }

    /// The selected style's glass (spec/themes.md, Glass): nil for Default and a flat style, inside `plain`, and with
    /// Increase contrast, where there is no backdrop, rim gradient, glow, pointer light or inset outline.
    static var glass: NotchTheme.Glass? { isStyled && !DisplayOptions.increaseContrast ? style?.glass : nil }
    /// An inset card's outline from top to bottom while `glass` is on; nil otherwise.
    static var inset: (top: NSColor, bottom: NSColor)? { glass == nil ? nil : colors.inset }
    /// A style's background opacity, 0 to 100: 100 with Reduce transparency, and for glass with Increase contrast.
    static func opacity(_ theme: NotchTheme) -> Int {
        DisplayOptions.reduceTransparency || (theme.glass != nil && DisplayOptions.increaseContrast) ? 100 : theme.opacity
    }
    static let control = NSColor(white: 1, alpha: 0.07)
    static let controlHover = NSColor(white: 1, alpha: 0.12)
    static let controlPressed = NSColor(white: 1, alpha: 0.17)
    static let textPrimary = rgb(0xF4F4F7)
    /// Glass lightens secondary and tertiary text; increased contrast and what a style does not cover keep the dark palette's.
    static var textSecondary: NSColor { glass == nil ? standardSecondary : glassSecondary }
    static var textTertiary: NSColor { glass == nil ? standardTertiary : glassTertiary }
    private static let standardSecondary = rgb(0xA1A1AD), standardTertiary = rgb(0x6F6F7B)
    private static let glassSecondary = color(NotchTheme.Glass.secondaryText), glassTertiary = color(NotchTheme.Glass.tertiaryText)
    static let onAccent = rgb(0x0B0B0D)
    static let dark = NSAppearance(named: .darkAqua)

    /// A Settings, Appearance swatch; nil follows the macOS accent.
    static var accentOverride: NSColor?

    /// The style's, the chosen or the system accent, resolved for the dark surface. Glass lifts a dark accent so it reads on
    /// the lit tint; with increased contrast it is `accent` as it is.
    static var accent: NSColor {
        if glass != nil, let accent = colors.glassAccent { return accent }
        if let accent = colors.accent { return accent }
        if let accentOverride { return accentOverride }
        var color = NSColor.systemBlue
        dark?.performAsCurrentDrawingAppearance {
            color = NSColor.controlAccentColor.usingColorSpace(.sRGB) ?? .systemBlue
        }
        return color
    }
    static var accentSoft: NSColor { accent.withAlphaComponent(0.24) }
    static var accentHover: NSColor {
        if glass != nil, let hover = colors.glassAccentHover { return hover }
        return colors.accentHover ?? accent.blended(withFraction: 0.15, of: .white) ?? accent
    }
    /// Behind selected text, which macOS colors with its own accent.
    static var textSelection: NSColor { isStyled ? accent.withAlphaComponent(0.32) : .selectedTextBackgroundColor }
}

/// The macOS display options a style follows (spec/themes.md). Tests and the smoke test stand in for the system's
/// values, so the fallbacks are checked whatever this Mac is set to; nil reads the system.
enum DisplayOptions {
    static var reduceTransparencyOverride: Bool?
    static var increaseContrastOverride: Bool?
    static var reduceTransparency: Bool { reduceTransparencyOverride ?? NSWorkspace.shared.accessibilityDisplayShouldReduceTransparency }
    static var increaseContrast: Bool { increaseContrastOverride ?? NSWorkspace.shared.accessibilityDisplayShouldIncreaseContrast }
}

/// Effective "animations allowed": the user's setting AND the macOS Reduce Motion setting.
enum Motion {
    static var userReduced = false
    static var enabled: Bool { !userReduced && !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion }
    /// A keyboard shortcut is running: what it opens, closes or switches appears at once (spec/ui-conventions.md, Motion).
    private(set) static var instant = false

    static func fromKeyboard(_ action: () -> Void) {
        let was = instant
        instant = true
        defer { instant = was }
        action()
    }

    static let easeOut = CAMediaTimingFunction(controlPoints: 0.22, 1, 0.36, 1)
    static let easeIn = CAMediaTimingFunction(controlPoints: 0.4, 0, 1, 1)

    /// Runs `changes` inside an implicit animation, or directly when motion is off.
    static func animate(_ duration: TimeInterval, timing: CAMediaTimingFunction = easeOut,
                        _ changes: () -> Void, completion: (() -> Void)? = nil) {
        guard enabled else { changes(); completion?(); return }
        NSAnimationContext.runAnimationGroup({ context in
            context.duration = duration
            context.timingFunction = timing
            context.allowsImplicitAnimation = true
            changes()
        }, completionHandler: completion)
    }
}

extension NSFont {
    /// Built once per size, weight and digit style: resolving a rounded system font walks every
    /// system font variant (thousands of allocations), and many views ask for the same few.
    static func rounded(_ size: CGFloat, weight: NSFont.Weight = .regular, monospacedDigits: Bool = false) -> NSFont {
        let key = RoundedKey(size: size, weight: weight.rawValue, monospacedDigits: monospacedDigits)
        roundedLock.lock(); defer { roundedLock.unlock() }
        if let font = roundedFonts[key] { return font }
        let base = monospacedDigits ? NSFont.monospacedDigitSystemFont(ofSize: size, weight: weight) : NSFont.systemFont(ofSize: size, weight: weight)
        let font = base.fontDescriptor.withDesign(.rounded).flatMap { NSFont(descriptor: $0, size: size) } ?? base
        roundedFonts[key] = font
        return font
    }

    private struct RoundedKey: Hashable { let size: CGFloat, weight: CGFloat, monospacedDigits: Bool }
    private static var roundedFonts: [RoundedKey: NSFont] = [:]
    private static let roundedLock = NSLock()
}
