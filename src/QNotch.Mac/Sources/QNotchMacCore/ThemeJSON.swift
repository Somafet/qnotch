import Foundation

/// A JSON value that keeps the order of an object's keys, so a reader can name the first problem in file order as the
/// other app does (spec/picture-themes.md, Checks). Only text that `JSONSerialization` accepted reaches it.
indirect enum ThemeJSON {
    case object([(key: String, value: ThemeJSON)])
    case array([ThemeJSON])
    /// Nil: an escaped half of a surrogate pair, which is no text.
    case string(String?)
    case number(Double)
    case bool(Bool)
    case null

    struct Invalid: Error {}

    /// Parses UTF-8 text that holds one value. A key twice in one object is refused, as on Windows.
    static func parse(_ bytes: [UInt8]) throws -> ThemeJSON {
        var reader = Reader(bytes: bytes)
        let value = try reader.value()
        reader.space()
        guard reader.at == bytes.count else { throw Invalid() }
        return value
    }

    /// The value as `JSONSerialization` gives it, for the readers of version 1 and 2 themes.
    var plain: Any {
        switch self {
        case .object(let entries): return Dictionary(entries.map { ($0.key, $0.value.plain) }, uniquingKeysWith: { _, last in last })
        case .array(let items): return items.map(\.plain)
        case .string(let text): return text ?? NSNull()
        case .number(let number): return NSNumber(value: number)
        case .bool(let flag): return flag as NSNumber
        case .null: return NSNull()
        }
    }

    private struct Reader {
        let bytes: [UInt8]
        var at = 0

        mutating func space() {
            while at < bytes.count, [0x20, 0x09, 0x0A, 0x0D].contains(bytes[at]) { at += 1 }
        }

        mutating func value() throws -> ThemeJSON {
            space()
            guard at < bytes.count else { throw Invalid() }
            switch bytes[at] {
            case UInt8(ascii: "{"):
                at += 1
                var entries: [(key: String, value: ThemeJSON)] = []
                var keys = Set<String>()
                space()
                if at < bytes.count, bytes[at] == UInt8(ascii: "}") { at += 1; return .object(entries) }
                while true {
                    space()
                    guard case .string(let key?) = try value(), keys.insert(key).inserted else { throw Invalid() }
                    space()
                    try expect(":")
                    entries.append((key, try value()))
                    space()
                    if try next(",", or: "}") { return .object(entries) }
                }
            case UInt8(ascii: "["):
                at += 1
                var items: [ThemeJSON] = []
                space()
                if at < bytes.count, bytes[at] == UInt8(ascii: "]") { at += 1; return .array(items) }
                while true {
                    items.append(try value())
                    space()
                    if try next(",", or: "]") { return .array(items) }
                }
            case UInt8(ascii: "\""): return .string(try string())
            case UInt8(ascii: "t"): try word("true"); return .bool(true)
            case UInt8(ascii: "f"): try word("false"); return .bool(false)
            case UInt8(ascii: "n"): try word("null"); return .null
            default: return .number(try number())
            }
        }

        mutating func expect(_ character: Character) throws {
            guard at < bytes.count, bytes[at] == character.asciiValue else { throw Invalid() }
            at += 1
        }

        /// True at `end`, false at `separator`.
        mutating func next(_ separator: Character, or end: Character) throws -> Bool {
            guard at < bytes.count else { throw Invalid() }
            if bytes[at] == end.asciiValue { at += 1; return true }
            try expect(separator)
            return false
        }

        mutating func word(_ text: String) throws {
            let word = Array(text.utf8)
            guard at + word.count <= bytes.count, Array(bytes[at..<at + word.count]) == word else { throw Invalid() }
            at += word.count
        }

        mutating func number() throws -> Double {
            let start = at
            while at < bytes.count, "+-0123456789.eE".utf8.contains(bytes[at]) { at += 1 }
            guard at > start, let number = Double(String(decoding: bytes[start..<at], as: UTF8.self)) else { throw Invalid() }
            return number
        }

        mutating func string() throws -> String? {
            at += 1
            // Most strings, and every picture, have no escapes.
            var end = at
            while end < bytes.count, bytes[end] != UInt8(ascii: "\""), bytes[end] != UInt8(ascii: "\\") { end += 1 }
            if end < bytes.count, bytes[end] == UInt8(ascii: "\"") {
                defer { at = end + 1 }
                return String(decoding: bytes[at..<end], as: UTF8.self)
            }
            var units: [UInt16] = []
            var plain: [UInt8] = []
            var broken = false
            func flush() {
                guard !plain.isEmpty else { return }
                units.append(contentsOf: String(decoding: plain, as: UTF8.self).utf16)
                plain.removeAll(keepingCapacity: true)
            }
            while true {
                guard at < bytes.count else { throw Invalid() }
                let byte = bytes[at]
                at += 1
                if byte == UInt8(ascii: "\"") { break }
                guard byte == UInt8(ascii: "\\") else { plain.append(byte); continue }
                flush()
                guard at < bytes.count else { throw Invalid() }
                let escape = bytes[at]
                at += 1
                switch escape {
                case UInt8(ascii: "\""), UInt8(ascii: "\\"), UInt8(ascii: "/"): units.append(UInt16(escape))
                case UInt8(ascii: "b"): units.append(0x08)
                case UInt8(ascii: "f"): units.append(0x0C)
                case UInt8(ascii: "n"): units.append(0x0A)
                case UInt8(ascii: "r"): units.append(0x0D)
                case UInt8(ascii: "t"): units.append(0x09)
                case UInt8(ascii: "u"):
                    guard at + 4 <= bytes.count, let unit = UInt16(String(decoding: bytes[at..<at + 4], as: UTF8.self), radix: 16) else { throw Invalid() }
                    units.append(unit)
                    at += 4
                default: throw Invalid()
                }
            }
            flush()
            // A lone half of a surrogate pair cannot be text.
            var index = 0
            while index < units.count {
                let unit = units[index]
                if UTF16.isLeadSurrogate(unit) {
                    if index + 1 < units.count, UTF16.isTrailSurrogate(units[index + 1]) { index += 2; continue }
                    broken = true
                } else if UTF16.isTrailSurrogate(unit) {
                    broken = true
                }
                index += 1
            }
            return broken ? nil : String(decoding: units, as: UTF16.self)
        }
    }
}
