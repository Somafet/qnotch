import Foundation

/// RFC 3339 timestamps (`2026-12-10T15:16:18.823Z`, `…+01:00`) as `ISO8601DateFormatter` with
/// `.withInternetDateTime` reads them, with or without fractional seconds. The common shape is
/// read straight from the bytes; anything else goes to one shared formatter pair, so reading many
/// dates no longer builds a formatter each time.
public enum InternetDate {
    public static func parse(_ text: String) -> Date? {
        if let date = fast(text) { return date }
        lock.lock(); defer { lock.unlock() }
        return fractional.date(from: text) ?? whole.date(from: text)
    }

    private static let lock = NSLock()
    private static let fractional: ISO8601DateFormatter = {
        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return formatter
    }()
    private static let whole: ISO8601DateFormatter = {
        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime]
        return formatter
    }()

    /// `YYYY-MM-DDTHH:MM:SS`, then up to nine fraction digits (the formatter keeps milliseconds; this
    /// keeps more, well under any shown precision), then `Z` or `±HH:MM`; nil otherwise.
    static func fast(_ text: String) -> Date? {
        var utf8 = text.utf8.makeIterator()
        var bytes: (UInt8, Int) = (0, 0)
        func next() -> UInt8? { bytes.1 += 1; return utf8.next() }
        func number(_ count: Int) -> Int? {
            var value = 0
            for _ in 0..<count {
                guard let byte = next(), byte >= 0x30, byte <= 0x39 else { return nil }
                value = value * 10 + Int(byte - 0x30)
            }
            return value
        }
        func expect(_ byte: UInt8) -> Bool { next() == byte }
        guard let year = number(4), expect(0x2D), let month = number(2), expect(0x2D), let day = number(2), expect(0x54),
              let hour = number(2), expect(0x3A), let minute = number(2), expect(0x3A), let second = number(2),
              (1...12).contains(month), (1...31).contains(day), hour < 24, minute < 60, second < 60 else { return nil }
        var fraction = 0.0
        var byte = next()
        if byte == 0x2E {
            var digits = 0, value = 0
            byte = next()
            while let current = byte, current >= 0x30, current <= 0x39 {
                digits += 1
                guard digits <= 9 else { return nil }
                value = value * 10 + Int(current - 0x30)
                byte = next()
            }
            guard digits > 0 else { return nil }
            fraction = Double(value) / pow(10, Double(digits))
        }
        var offset = 0
        switch byte {
        case 0x5A?: break
        case let sign? where sign == 0x2B || sign == 0x2D:
            guard let hours = number(2), expect(0x3A), let minutes = number(2), hours < 24, minutes < 60 else { return nil }
            offset = (hours * 3600 + minutes * 60) * (sign == 0x2B ? 1 : -1)
        default: return nil
        }
        guard next() == nil else { return nil }
        var parts = tm()
        parts.tm_year = Int32(year - 1900)
        parts.tm_mon = Int32(month - 1)
        parts.tm_mday = Int32(day)
        parts.tm_hour = Int32(hour)
        parts.tm_min = Int32(minute)
        parts.tm_sec = Int32(second)
        let seconds = timegm(&parts)
        // timegm normalizes out-of-range days (Feb 30); the formatter rejects them.
        guard parts.tm_mday == Int32(day), parts.tm_mon == Int32(month - 1) else { return nil }
        return Date(timeIntervalSince1970: TimeInterval(seconds - offset) + fraction)
    }
}
