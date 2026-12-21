import Foundation

/// Why a theme file or a collection was refused or could not be written (spec/themes.md, Errors).
public enum ThemeError: Error, Equatable {
    case read, tooLarge, notATheme, newerVersion, fields, name, opacity
    /// The key of the color that cannot be used.
    case color(String)
    case material, sheen
    /// A theme collection failed any check besides its size; it never says which.
    case collection
    case save, export

    public var code: String {
        switch self {
        case .read: return "read"
        case .tooLarge: return "too-large"
        case .notATheme: return "not-a-theme"
        case .newerVersion: return "newer-version"
        case .fields: return "fields"
        case .name: return "name"
        case .opacity: return "opacity"
        case .color: return "color"
        case .material: return "material"
        case .sheen: return "sheen"
        case .collection: return "collection"
        case .save: return "save"
        case .export: return "export"
        }
    }
}

/// One theme file (spec/themes.md, Theme file): the colors of a style. Data only. Reading checks everything and
/// never repairs a value, so a theme always holds colors the app's fixed text stays readable on.
public struct NotchTheme: Equatable {
    /// An sRGB color, each channel 0 to 255.
    public struct Color: Equatable {
        public let red: Int, green: Int, blue: Int
        public init(red: Int, green: Int, blue: Int) { self.red = red; self.green = green; self.blue = blue }
        public static let white = Color(red: 255, green: 255, blue: 255)
        public static let black = Color(red: 0, green: 0, blue: 0)

        /// `#` and six hexadecimal digits, nothing else.
        init?(_ text: String) {
            let bytes = Array(text.utf8)
            guard bytes.count == 7, bytes[0] == UInt8(ascii: "#") else { return nil }
            var digits: [Int] = []
            for byte in bytes.dropFirst() {
                switch byte {
                case UInt8(ascii: "0")...UInt8(ascii: "9"): digits.append(Int(byte - UInt8(ascii: "0")))
                case UInt8(ascii: "a")...UInt8(ascii: "f"): digits.append(Int(byte - UInt8(ascii: "a")) + 10)
                case UInt8(ascii: "A")...UInt8(ascii: "F"): digits.append(Int(byte - UInt8(ascii: "A")) + 10)
                default: return nil
                }
            }
            self.init(red: digits[0] * 16 + digits[1], green: digits[2] * 16 + digits[3], blue: digits[4] * 16 + digits[5])
        }

        public var hex: String { String(format: "#%02X%02X%02X", red, green, blue) }

        /// `self + (other - self) × amount` per channel, rounded to the nearest integer.
        public func mix(_ other: Color, _ amount: Double) -> Color {
            func channel(_ a: Int, _ b: Int) -> Int { Int((Double(a) + Double(b - a) * amount).rounded()) }
            return Color(red: channel(red, other.red), green: channel(green, other.green), blue: channel(blue, other.blue))
        }

        /// The relative luminance of the sRGB color, as contrast ratios use it.
        public var luminance: Double {
            func linear(_ channel: Int) -> Double {
                let value = Double(channel) / 255
                return value <= 0.03928 ? value / 12.92 : pow((value + 0.055) / 1.055, 2.4)
            }
            return 0.2126 * linear(red) + 0.7152 * linear(green) + 0.0722 * linear(blue)
        }

        /// The contrast ratio with `other`, from 1 to 21.
        public func contrast(_ other: Color) -> Double {
            let (a, b) = (luminance, other.luminance)
            return (max(a, b) + 0.05) / (min(a, b) + 0.05)
        }

        /// `E(c)` (spec/themes.md, Readable light): scaled toward black, keeping its hue, until it fits the light cap.
        public var bounded: Color {
            var scale = 1.0
            for (channel, cap) in [(red, Glass.cap.red), (green, Glass.cap.green), (blue, Glass.cap.blue)] where channel > 0 {
                scale = min(scale, Double(cap) / Double(channel))
            }
            func channel(_ value: Int) -> Int { Int((Double(value) * scale).rounded()) }
            return Color(red: channel(red), green: channel(green), blue: channel(blue))
        }
    }

    /// The light of a version 2 file (spec/themes.md, Glass). The version 1 values stay the safe base: a still reflection
    /// over the tint stays within the light cap, and brighter light sits only on the edges, where no text is.
    public struct Glass: Equatable {
        public let rimStart: Color, rimEnd: Color
        /// 0 to 100: how strong the light is.
        public let sheen: Int
        public init(rimStart: Color, rimEnd: Color, sheen: Int) { self.rimStart = rimStart; self.rimEnd = rimEnd; self.sheen = sheen }

        /// The brightest the tint can get under text with every light on it: `#44446A`.
        public static let cap = Color(red: 68, green: 68, blue: 106)
        /// Glass text in place of the dark palette's `#A1A1AD` and `#6F6F7B`.
        public static let secondaryText = Color(red: 0xBF, green: 0xC1, blue: 0xD0)
        public static let tertiaryText = Color(red: 0x9B, green: 0x9B, blue: 0xAD)

        /// `s`: `sheen / 100`.
        public var strength: Double { Double(sheen) / 100 }

        // MARK: Reflection

        /// The three soft lights over the tint, in drawing order.
        public enum Light: CaseIterable { case wash, highlight, satin }

        /// On the collapsed surface and the satellites, Wash and Highlight are this much stronger.
        public static let collapsedBoost = 1.25

        /// A light's color: the bounded end of a rim color.
        public func color(_ light: Light) -> Color { light == .highlight ? rimEnd.bounded : rimStart.bounded }

        /// A light's alpha at its center.
        public func alpha(_ light: Light, collapsed: Bool = false) -> Double {
            let boost = collapsed && light != .satin ? Self.collapsedBoost : 1
            switch light {
            case .wash: return (0.20 + 0.40 * strength) * boost
            case .highlight: return (0.14 + 0.30 * strength) * boost
            case .satin: return 0.08 + 0.20 * strength
            }
        }

        /// An ellipse's center and radii as fractions of the surface's width and height, measured from its top left.
        public static func ellipse(_ light: Light) -> (x: Double, y: Double, rx: Double, ry: Double)? {
            switch light {
            case .wash: return (0.15, 0, 0.60, 1.10)
            case .highlight: return (0.86, 0.30, 0.32, 0.90)
            case .satin: return nil
            }
        }

        /// The satin band: through (`0.40 w`, `0.50 h`), rising to the right at 60° to the horizontal, `0.12 w` wide.
        public static let satinCenter = (x: 0.40, y: 0.50), satinAngle = 60.0, satinWidth = 0.12

        /// The band's unit normal, pointing right and down, with y measured down from the top.
        public static var satinNormal: (x: Double, y: Double) {
            let angle = satinAngle * .pi / 180
            return (sin(angle), cos(angle))
        }

        /// `1 - smoothstep(0, 1, r)`: from 1 at a light's center to 0 at its edge and beyond.
        public static func falloff(_ r: Double) -> Double {
            let t = min(1, max(0, r))
            return 1 - t * t * (3 - 2 * t)
        }

        /// The normalized distance `r` of a point from a light's center, the point measured from the surface's top left.
        public static func distance(_ light: Light, x: Double, y: Double, width: Double, height: Double) -> Double {
            let w = max(width, 1), h = max(height, 1)
            if let shape = ellipse(light) {
                let dx = (x - shape.x * w) / (shape.rx * w), dy = (y - shape.y * h) / (shape.ry * h)
                return (dx * dx + dy * dy).squareRoot()
            }
            let normal = satinNormal
            let across = (x - satinCenter.x * w) * normal.x + (y - satinCenter.y * h) * normal.y
            return abs(across) / (satinWidth * w / 2)
        }

        /// Each light's color and alpha at a point, in drawing order.
        public func reflection(x: Double, y: Double, width: Double, height: Double, collapsed: Bool = false) -> [(color: Color, alpha: Double)] {
            Light.allCases.map { light in
                (color(light), alpha(light, collapsed: collapsed) * Self.falloff(Self.distance(light, x: x, y: y, width: width, height: height)))
            }
        }

        // MARK: Edges

        /// The rim's alpha: `0.35 + 0.65 × sheen / 100`.
        public var rimAlpha: Double { 0.35 + 0.65 * strength }
        /// The glow's alpha at the outline: `0.25 × sheen / 100`. It fades to nothing 6 inside.
        public var glowAlpha: Double { 0.25 * strength }
        /// How far the rim mixes toward white right under the pointer: `0.5 × sheen / 100`.
        public var pointerPeak: Double { 0.5 * strength }
        /// How far a point of the rim `distance` from the pointer mixes toward white.
        public func pointerLight(at distance: Double) -> Double { pointerPeak * max(0, 1 - distance / Self.pointerReach) }

        /// The glow's width inside the open panel's outline, and the pointer light's reach.
        public static let glowWidth = 6.0, pointerReach = 96.0

        /// The two catchlights on the rim: at the outline point nearest the top-left corner, and nearest the bottom-right.
        public enum Catchlight: CaseIterable { case upper, lower }

        /// What a catchlight mixes the rim toward.
        public func color(_ catchlight: Catchlight) -> Color { catchlight == .upper ? .white : rimEnd.mix(.white, 0.6) }
        /// How far a catchlight mixes the rim at its center: `0.40 + 0.60 × s`, and 0.6 times that at the bottom right.
        public func peak(_ catchlight: Catchlight) -> Double { (0.40 + 0.60 * strength) * (catchlight == .upper ? 1 : 0.6) }
        /// `R = min(32, 0.5 × h)`: where a catchlight ends on a surface `height` tall.
        public static func catchlightRadius(height: Double) -> Double { min(32, 0.5 * max(0, height)) }
        /// `f` at `distance` from a catchlight's center: `peak × max(0, 1 - d / R)²`.
        public func catchlight(_ catchlight: Catchlight, at distance: Double, height: Double) -> Double {
            let radius = Self.catchlightRadius(height: height)
            guard radius > 0 else { return 0 }
            let falloff = max(0, 1 - distance / radius)
            return peak(catchlight) * falloff * falloff
        }

        /// The lower bevel: `mix(rimEnd, #FFFFFF, 0.35)` from `0.10 + 0.25 × s` at the outline to nothing 3 inside.
        public var bevelColor: Color { rimEnd.mix(.white, 0.35) }
        public var bevelAlpha: Double { 0.10 + 0.25 * strength }
        public static let bevelWidth = 3.0
    }

    /// The accent on glass (spec/themes.md, Readable light): `accent` when it reaches 4.5:1 on the light cap, otherwise
    /// mixed toward white in steps of 0.05 until it does. Nil for a flat style, whose accent is `accent`.
    public var glassAccent: Color? {
        guard glass != nil else { return nil }
        return Self.lifted(accent)
    }

    /// `accent`, or the least lift toward white that reaches 4.5:1 on the light cap.
    public static func lifted(_ accent: Color) -> Color {
        for step in 0...20 {
            let lifted = accent.mix(.white, Double(step) * 0.05)
            if lifted.contrast(Glass.cap) >= 4.5 { return lifted }
        }
        return .white
    }

    public static let fileExtension = "qnotchtheme"
    public static let maximumBytes = 8192
    static let keys = ["version", "name", "top", "bottom", "card", "border", "accent", "opacity"]
    static let glassKeys = ["material", "rimStart", "rimEnd", "sheen"]

    public let name: String
    public let top: Color, bottom: Color, card: Color, border: Color, accent: Color
    /// 85 to 100: the background fill only.
    public let opacity: Int
    /// Version 2 files only; nil for a flat style, which never becomes glass.
    public let glass: Glass?
    /// Picture themes only, which come only in a version 2 collection (spec/picture-themes.md).
    public let pictures: PictureTheme?

    /// The file's version: 2 for glass, 3 or 4 for a picture theme.
    public var version: Int { pictures?.version ?? (glass == nil ? 1 : 2) }

    /// An inset card's outline from top to bottom: set into the glass, without a bright lower edge. Nil for a flat style.
    public var insetOutline: (top: Color, bottom: Color)? {
        glass.map { (border.mix(.black, 0.4), border.mix($0.rimEnd, 0.2)) }
    }

    // MARK: Reading

    /// Reads at most one byte more than a theme may have, then checks it.
    public init(contentsOf url: URL) throws {
        try self.init(data: Self.read(url, maximum: Self.maximumBytes))
    }

    /// Checks the bytes of a file in the contract's order and reports the first problem.
    public init(data: Data) throws {
        guard data.count <= Self.maximumBytes else { throw ThemeError.tooLarge }
        guard let object = Self.object(data) as? [String: Any] else { throw ThemeError.notATheme }
        try self.init(object: object)
    }

    /// Steps 3 to 10 of Reading a file, for a file and for each entry of a collection.
    init(object: [String: Any]) throws {
        guard let version = Self.whole(object["version"]), version >= 1 else { throw ThemeError.notATheme }
        guard version <= 2 else { throw ThemeError.newerVersion }
        let glassy = version == 2
        guard Set(object.keys) == Set(Self.keys + (glassy ? Self.glassKeys : [])) else { throw ThemeError.fields }
        guard let name = object["name"] as? String, Self.isName(name) else { throw ThemeError.name }
        guard let percent = Self.whole(object["opacity"]), (85...100).contains(percent) else { throw ThemeError.opacity }
        let opacity = Int(percent)

        // A see-through background is blended over a white window here, so it has to be darker.
        func blended(_ channel: Int) -> Int { channel * opacity + 255 * (100 - opacity) }
        func background(_ c: Color) -> Bool { blended(c.red) <= 100 * 52 && blended(c.green) <= 100 * 52 && blended(c.blue) <= 100 * 80 }
        func color(_ key: String, _ allowed: (Color) -> Bool = { _ in true }) throws -> Color {
            guard let text = object[key] as? String, let color = Color(text), allowed(color) else { throw ThemeError.color(key) }
            return color
        }
        top = try color("top", background)
        bottom = try color("bottom", background)
        card = try color("card") { $0.red <= 44 && $0.green <= 44 && $0.blue <= 72 }
        border = try color("border") { $0.red <= 96 && $0.green <= 96 && $0.blue <= 128 }
        accent = try color("accent", Self.isAccent)
        if glassy {
            guard object["material"] as? String == "glass" else { throw ThemeError.material }
            let rimStart = try color("rimStart"), rimEnd = try color("rimEnd")
            guard let sheen = Self.whole(object["sheen"]), (0...100).contains(sheen) else { throw ThemeError.sheen }
            glass = Glass(rimStart: rimStart, rimEnd: rimEnd, sheen: Int(sheen))
        } else {
            glass = nil
        }
        self.name = name
        self.opacity = opacity
        pictures = nil
    }

    /// A picture theme, read by `PictureTheme.read`.
    init(name: String, top: Color, bottom: Color, card: Color, border: Color, accent: Color, opacity: Int, pictures: PictureTheme) {
        self.name = name; self.top = top; self.bottom = bottom; self.card = card; self.border = border; self.accent = accent
        self.opacity = opacity; glass = nil; self.pictures = pictures
    }

    /// At most `maximum + 1` bytes of a regular file, so a larger one is known to be too large without reading it all.
    static func read(_ url: URL, maximum: Int) throws -> Data {
        // Nonblocking, so a pipe someone named like a theme is refused instead of waited for.
        let descriptor = open(url.path, O_RDONLY | O_NONBLOCK | O_CLOEXEC)
        guard descriptor >= 0 else { throw ThemeError.read }
        let file = FileHandle(fileDescriptor: descriptor, closeOnDealloc: true)
        var info = stat()
        guard fstat(descriptor, &info) == 0, info.st_mode & S_IFMT == S_IFREG else { throw ThemeError.read }
        do { return try file.read(upToCount: maximum + 1) ?? Data() } catch { throw ThemeError.read }
    }

    /// The JSON value of strict UTF-8 text, after one byte order mark; nil for anything else.
    static func object(_ data: Data) -> Any? {
        let mark: [UInt8] = [0xEF, 0xBB, 0xBF]
        let bytes = data.starts(with: mark) ? Data(data.dropFirst(mark.count)) : data
        // JSONSerialization guesses the encoding and skips a mark of its own; only plain UTF-8 reaches it.
        guard !bytes.starts(with: mark), !bytes.contains(0), String(data: bytes, encoding: .utf8) != nil else { return nil }
        return try? JSONSerialization.jsonObject(with: bytes)
    }

    /// A JSON number with a whole value, however it is written (94, 94.0, 9.4e1). `true` is an NSNumber too.
    static func whole(_ value: Any?) -> Double? {
        guard let number = value as? NSNumber, CFGetTypeID(number) != CFBooleanGetTypeID() else { return nil }
        let double = number.doubleValue
        return double.isFinite && double == double.rounded() ? double : nil
    }

    static func isAccent(_ c: Color) -> Bool { 21 * c.red + 72 * c.green + 7 * c.blue >= 16100 }

    static func isName(_ name: String) -> Bool {
        func plain(_ byte: UInt8?) -> Bool {
            guard let byte else { return false }
            return (UInt8(ascii: "0")...UInt8(ascii: "9")).contains(byte) || (UInt8(ascii: "A")...UInt8(ascii: "Z")).contains(byte)
                || (UInt8(ascii: "a")...UInt8(ascii: "z")).contains(byte)
        }
        let bytes = name.utf8
        return (1...24).contains(bytes.count) && plain(bytes.first) && plain(bytes.last)
            && bytes.allSatisfy { plain($0) || $0 == UInt8(ascii: " ") || $0 == UInt8(ascii: "-") }
    }

    // MARK: Writing

    /// The canonical form both apps write: version 1 for a flat style, version 2 for glass. No value needs escaping: a
    /// name has none of the characters that do.
    public var text: String {
        var lines = [
            "\"version\": \(version)", "\"name\": \"\(name)\"", "\"top\": \"\(top.hex)\"", "\"bottom\": \"\(bottom.hex)\"",
            "\"card\": \"\(card.hex)\"", "\"border\": \"\(border.hex)\"", "\"accent\": \"\(accent.hex)\"", "\"opacity\": \(opacity)"
        ]
        if let glass {
            lines += ["\"material\": \"glass\"", "\"rimStart\": \"\(glass.rimStart.hex)\"", "\"rimEnd\": \"\(glass.rimEnd.hex)\"", "\"sheen\": \(glass.sheen)"]
        }
        return "{\n" + lines.map { "  " + $0 }.joined(separator: ",\n") + "\n}\n"
    }

    /// Writes the canonical form to a temporary file that then replaces `url`: a failure leaves the old file as it was.
    public func write(to url: URL) throws { try Data(text.utf8).write(to: url, options: .atomic) }

    // MARK: Styles

    /// The saved values of the setting (spec/themes.md, Tiles).
    public static let defaultStyle = "default", customStyle = "custom"
    public static let builtInStyles = ["midnight", "lagoon", "ember", "orchid", "graphite", "frost"]
    /// `pack-1` to `pack-8`: the installed collection's themes, in file order.
    public static let collectionStyles = (1...ThemeCollection.maximumThemes).map { "pack-\($0)" }
    public static func knownStyle(_ value: String?) -> String {
        guard let value, value == customStyle || value == LiquidGlass.style || builtInStyles.contains(value) || collectionStyles.contains(value) else {
            return defaultStyle
        }
        return value
    }
    /// The position in the collection a saved `pack-N` stands for, from 0; nil for any other value.
    public static func collectionIndex(_ style: String) -> Int? { collectionStyles.firstIndex(of: style) }

    /// The style the user imported, kept in the app's data directory.
    public static let customFileName = "custom.qnotchtheme"

    /// The app's own styles by saved value, read with the same checks as an import the first time one is needed.
    public static let builtIn: [String: NotchTheme] = {
        guard let directory else { return [:] }
        return Dictionary(uniqueKeysWithValues: builtInStyles.compactMap { id in
            (try? NotchTheme(contentsOf: directory.appendingPathComponent(id + ".json"))).map { (id, $0) }
        })
    }()

    /// `Contents/Resources/themes`, or the repository's `themes/` for a development binary or a test run.
    private static let directory = L.directory(named: "themes", resources: Bundle.main.resourceURL, executable: Bundle.main.executableURL,
                                               code: Bundle(for: Marker.self).bundleURL) {
        FileManager.default.fileExists(atPath: $0.appendingPathComponent("midnight.json").path)
    }
    private final class Marker {}
}

/// A theme collection (spec/themes.md, Theme collection): one to eight styles that install together. Version 1 holds glass
/// styles, version 2 also picture themes (spec/picture-themes.md). The whole file passes or nothing is installed, and a refusal
/// never says which entry or check failed.
public struct ThemeCollection: Equatable {
    public static let fileExtension = "qnotchpack"
    /// The most a collection may have, and the most one of version 1 may have.
    public static let maximumBytes = 8 * 1024 * 1024, maximumBytes1 = 65536
    public static let maximumThemes = 8
    /// The installed collection, kept in the app's data directory.
    public static let fileName = "collection.qnotchpack"

    /// In file order: `pack-1` is the first.
    public let themes: [NotchTheme]
    /// 1 or 2.
    public let version: Int
    /// The bytes of the installed copy: a version 2 file as it was picked, version 1 in its canonical form.
    public let installed: Data

    /// A refusal and, for authors' tools and checks only, the place of the first problem (`themes[0].parts[0].x`).
    public struct Problem: Error, Equatable {
        public let error: ThemeError
        public let at: String?
    }

    /// Reads at most one byte more than a collection may have, then checks it. The pixels are not looked at (`prepare()`).
    public init(contentsOf url: URL) throws {
        try self.init(data: NotchTheme.read(url, maximum: Self.maximumBytes))
    }

    public init(data: Data) throws {
        do { self = try Self.read(data) } catch let problem as Problem { throw problem.error }
    }

    /// The problem with these bytes, or nil when they are a collection; the pixels are checked too, as an import does.
    public static func problem(in data: Data) -> Problem? {
        do {
            let collection = try read(data)
            if let at = collection.unpreparedAt() { return Problem(error: .collection, at: at) }
            return nil
        } catch let problem as Problem { return problem } catch { return Problem(error: .collection, at: nil) }
    }

    private static func read(_ data: Data) throws -> ThemeCollection {
        guard data.count <= maximumBytes else { throw Problem(error: .tooLarge, at: nil) }
        var problem = Problem(error: .collection, at: nil)
        // JSONSerialization decides what is JSON, as for a theme file; the ordered reader names places in file order.
        guard NotchTheme.object(data) != nil else { throw problem }
        let mark: [UInt8] = [0xEF, 0xBB, 0xBF]
        let bytes = [UInt8](data.starts(with: mark) ? data.dropFirst(mark.count) : data)
        guard let root = try? ThemeJSON.parse(bytes), case .object(let keys) = root else { throw problem }
        func field(_ value: ThemeJSON, _ key: String) -> ThemeJSON? {
            if case .object(let entries) = value { return entries.first { $0.key == key }?.value }
            return nil
        }
        func whole(_ value: ThemeJSON?) -> Double? {
            if case .number(let n)? = value, n.isFinite, n == n.rounded(.down) { return n }
            return nil
        }
        guard let version = whole(field(root, "version")), version >= 1 else { throw problem }
        guard version <= 2 else { throw Problem(error: .newerVersion, at: nil) }
        if version == 1, data.count > maximumBytes1 { throw Problem(error: .tooLarge, at: nil) }
        guard keys.count == Int(version) + 1, case .array(let entries)? = field(root, "themes") else { throw problem }
        if version == 2 {
            if entries.contains(where: { (whole(field($0, "version")) ?? 0) > 4 }) { throw Problem(error: .newerVersion, at: nil) }
            guard case .string(let name?)? = field(root, "name"), NotchTheme.isName(name) else { throw Problem(error: .collection, at: "name") }
        }
        guard (1...maximumThemes).contains(entries.count) else { throw problem }
        var themes: [NotchTheme] = []
        for entry in entries {
            let at = "themes[\(themes.count)]"
            if version == 2 { problem = Problem(error: .collection, at: at) }
            let theme: NotchTheme
            do {
                if version == 2, (whole(field(entry, "version")) ?? 0) >= 3 {
                    theme = try PictureTheme.read(entry, at: at)
                } else {
                    // A version 1 entry is a valid theme but not glass: refused too.
                    guard let fields = entry.plain as? [String: Any], let glass = try? NotchTheme(object: fields), glass.glass != nil else { throw problem }
                    theme = glass
                }
            } catch let broken as PictureTheme.Broken { throw Problem(error: .collection, at: broken.at) }
            // A name is ASCII only, so lowercasing it ignores exactly ASCII case.
            guard !themes.contains(where: { $0.name.lowercased() == theme.name.lowercased() }) else { throw problem }
            themes.append(theme)
        }
        let installed = version == 2 ? data : Data(ThemeCollection.text(themes).utf8)
        return ThemeCollection(themes: themes, version: Int(version), installed: installed)
    }

    private init(themes: [NotchTheme], version: Int, installed: Data) {
        self.themes = themes; self.version = version; self.installed = installed
    }

    /// Decodes and checks every picture of every theme, as an import does. False: the collection cannot be used.
    public func prepare() -> Bool { unpreparedAt() == nil }

    private func unpreparedAt() -> String? {
        for (index, theme) in themes.enumerated() {
            guard let pictures = theme.pictures else { continue }
            let at = pictures.problem()
            pictures.release() // only the one that shows stays decoded
            if let at { return "themes[\(index)].\(at)" }
        }
        return nil
    }

    /// The canonical form of a version 1 collection: each entry in the theme's own form, indented by four more spaces.
    public var text: String { Self.text(themes) }

    static func text(_ themes: [NotchTheme]) -> String {
        let entries = themes.map { theme in
            theme.text.dropLast().split(separator: "\n", omittingEmptySubsequences: false).map { "    " + $0 }.joined(separator: "\n")
        }
        return "{\n  \"version\": 1,\n  \"themes\": [\n" + entries.joined(separator: ",\n") + "\n  ]\n}\n"
    }

    /// Writes the installed copy to a temporary file that then replaces `url`: a failure leaves the old file as it was.
    public func write(to url: URL) throws { try installed.write(to: url, options: .atomic) }
}
