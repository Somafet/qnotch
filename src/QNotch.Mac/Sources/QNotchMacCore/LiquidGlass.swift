import Foundation

/// Liquid Glass on the Mac (spec/themes.md, Liquid Glass (macOS)): the style `liquid-glass`, drawn with macOS's own glass
/// material. It is not a theme file, so nothing here can be exported, imported or carried by a setup code. Data only: the
/// shell decides from it what the notch wears.
public enum LiquidGlass {
    /// The saved value of the setting, the tile's identifier without its `style-` prefix.
    public static let style = "liquid-glass"
    /// The style that stands in while the glass cannot show.
    public static let standIn = "frost"

    /// Why the glass cannot show now, in the order they are checked. Nil: it shows.
    public enum Reason: String, CaseIterable {
        /// macOS before 26 has no Liquid Glass material.
        case os
        case transparency, contrast
        /// The material did not start.
        case failed

        /// The text identifier of the line under the tiles; `os` and `failed` share one.
        public var textID: String {
            switch self {
            case .transparency: return L.id("settings.appearance.style.liquid-glass.transparency")
            case .contrast: return L.id("settings.appearance.style.liquid-glass.contrast")
            case .os, .failed: return L.id("settings.appearance.style.liquid-glass.failed")
            }
        }
    }

    /// The first reason the glass cannot show, or nil when it can.
    public static func reason(available: Bool, reduceTransparency: Bool, increaseContrast: Bool, failed: Bool) -> Reason? {
        if !available { return .os }
        if reduceTransparency { return .transparency }
        if increaseContrast { return .contrast }
        if failed { return .failed }
        return nil
    }

    /// Light glass with near-black text, or dark glass with white text. macOS chooses it: the glass starts in the menu bar's tone,
    /// and macOS may turn it by itself for what is behind it.
    public enum Tone: Equatable {
        case dark, light

        /// Whether an appearance name is one of the dark ones (Dark Aqua, Vibrant Dark and their high-contrast forms).
        public init(appearanceName name: String) {
            self = name.contains("Dark") ? .dark : .light
        }
    }

    /// What is drawn on the glass in one tone. Text is opaque; fills are white or black at an alpha, over the glass.
    public struct Colors: Equatable {
        /// Primary, secondary and tertiary text.
        public let text: [NotchTheme.Color]
        /// The accent, under the pointer, and what stands on it.
        public let accent: NotchTheme.Color, accentHover: NotchTheme.Color, onAccent: NotchTheme.Color
        /// White (dark glass) or black (light glass): what controls and hairlines are made of.
        public let ink: NotchTheme.Color
        /// The alpha of a card, and of a card under the pointer. Cards are white on both glasses: lighter places.
        public let card: Double, cardHover: Double
        /// The alpha of a control at rest, under the pointer and pressed.
        public let control: Double, controlHover: Double, controlPressed: Double
        /// The alpha of a hairline, and of the strong one (focus, edit mode, pop-ups).
        public let hairline: Double, strongHairline: Double
        /// What must stay opaque on the glass: menus, pop-ups and notices the notch draws itself.
        public let raised: NotchTheme.Color
    }

    /// The colors of each tone: the same as Windows' (spec/themes.md, Readable), with fills of white or black.
    public static func colors(_ tone: Tone) -> Colors {
        func hex(_ text: String) -> NotchTheme.Color { NotchTheme.Color(text)! }
        switch tone {
        case .dark:
            return Colors(text: [hex("#FFFFFF"), hex("#F1F2F4"), hex("#EBECEE")], accent: hex("#F1F3F5"), accentHover: .white, onAccent: hex("#0B0B0D"),
                          ink: .white, card: 0.05, cardHover: 0.07, control: 0.05, controlHover: 0.08, controlPressed: 0.11, hairline: 0.06,
                          strongHairline: 0.24, raised: hex("#1B1C1E"))
        case .light:
            return Colors(text: [hex("#0A0A0C"), hex("#1E1F23"), hex("#292B30")], accent: hex("#1B1C1F"), accentHover: .black, onAccent: .white,
                          ink: .black, card: 0.30, cardHover: 0.42, control: 0.05, controlHover: 0.08, controlPressed: 0.12, hairline: 0.05,
                          strongHairline: 0.20, raised: hex("#F1F2F4"))
        }
    }
}
