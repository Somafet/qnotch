import Foundation

/// Why a theme file was refused or could not be written (spec/themes.md, Errors).
public enum ThemeError: Error, Equatable {
    case read, tooLarge, notATheme, newerVersion, fields, name, opacity
    /// The key of the color that cannot be used.
    case color(String)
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
    }

    public static let fileExtension = "qnotchtheme"
    public static let maximumBytes = 8192
    static let keys = ["version", "name", "top", "bottom", "card", "border", "accent", "opacity"]

    public let name: String
    public let top: Color, bottom: Color, card: Color, border: Color, accent: Color
    /// 85 to 100: the background fill only.
    public let opacity: Int

    // MARK: Reading

    /// Reads at most one byte more than a theme may have, then checks it.
    public init(contentsOf url: URL) throws {
        // Nonblocking, so a pipe someone named like a theme is refused instead of waited for.
        let descriptor = open(url.path, O_RDONLY | O_NONBLOCK | O_CLOEXEC)
        guard descriptor >= 0 else { throw ThemeError.read }
        let file = FileHandle(fileDescriptor: descriptor, closeOnDealloc: true)
        var info = stat()
        guard fstat(descriptor, &info) == 0, info.st_mode & S_IFMT == S_IFREG else { throw ThemeError.read }
        let data: Data
        do { data = try file.read(upToCount: Self.maximumBytes + 1) ?? Data() } catch { throw ThemeError.read }
        try self.init(data: data)
    }

    /// Checks the bytes of a file in the contract's order and reports the first problem.
    public init(data: Data) throws {
        guard data.count <= Self.maximumBytes else { throw ThemeError.tooLarge }
        let mark: [UInt8] = [0xEF, 0xBB, 0xBF]
        let bytes = data.starts(with: mark) ? Data(data.dropFirst(mark.count)) : data
        // JSONSerialization guesses the encoding and skips a mark of its own; only plain UTF-8 reaches it.
        guard !bytes.starts(with: mark), !bytes.contains(0), String(data: bytes, encoding: .utf8) != nil,
              let object = (try? JSONSerialization.jsonObject(with: bytes)) as? [String: Any],
              let version = Self.whole(object["version"]), version >= 1 else { throw ThemeError.notATheme }
        guard version == 1 else { throw ThemeError.newerVersion }
        guard Set(object.keys) == Set(Self.keys) else { throw ThemeError.fields }
        guard let name = object["name"] as? String, Self.isName(name) else { throw ThemeError.name }
        guard let percent = Self.whole(object["opacity"]), (85...100).contains(percent) else { throw ThemeError.opacity }
        let opacity = Int(percent)

        // A see-through background is blended over a white window here, so it has to be darker.
        func blended(_ channel: Int) -> Int { channel * opacity + 255 * (100 - opacity) }
        func background(_ c: Color) -> Bool { blended(c.red) <= 100 * 52 && blended(c.green) <= 100 * 52 && blended(c.blue) <= 100 * 80 }
        func color(_ key: String, _ allowed: (Color) -> Bool) throws -> Color {
            guard let text = object[key] as? String, let color = Color(text), allowed(color) else { throw ThemeError.color(key) }
            return color
        }
        top = try color("top", background)
        bottom = try color("bottom", background)
        card = try color("card") { $0.red <= 44 && $0.green <= 44 && $0.blue <= 72 }
        border = try color("border") { $0.red <= 96 && $0.green <= 96 && $0.blue <= 128 }
        accent = try color("accent") { 21 * $0.red + 72 * $0.green + 7 * $0.blue >= 16100 }
        self.name = name
        self.opacity = opacity
    }

    /// A JSON number with a whole value, however it is written (94, 94.0, 9.4e1). `true` is an NSNumber too.
    private static func whole(_ value: Any?) -> Double? {
        guard let number = value as? NSNumber, CFGetTypeID(number) != CFBooleanGetTypeID() else { return nil }
        let double = number.doubleValue
        return double.isFinite && double == double.rounded() ? double : nil
    }

    private static func isName(_ name: String) -> Bool {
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

    /// The canonical form both apps write. No value needs escaping: a name has none of the characters that do.
    public var text: String {
        """
        {
          "version": 1,
          "name": "\(name)",
          "top": "\(top.hex)",
          "bottom": "\(bottom.hex)",
          "card": "\(card.hex)",
          "border": "\(border.hex)",
          "accent": "\(accent.hex)",
          "opacity": \(opacity)
        }

        """
    }

    /// Writes the canonical form to a temporary file that then replaces `url`: a failure leaves the old file as it was.
    public func write(to url: URL) throws { try Data(text.utf8).write(to: url, options: .atomic) }

    // MARK: Styles

    /// The saved values of the setting (spec/themes.md, Tiles).
    public static let defaultStyle = "default", customStyle = "custom"
    public static let builtInStyles = ["midnight", "lagoon", "ember", "orchid", "graphite"]
    public static func knownStyle(_ value: String?) -> String {
        guard let value, value == customStyle || builtInStyles.contains(value) else { return defaultStyle }
        return value
    }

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
