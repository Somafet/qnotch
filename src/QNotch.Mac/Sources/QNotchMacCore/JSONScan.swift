import Foundation

/// Finds one top-level member of a JSON object without parsing the rest, for large files read
/// for a single key (`~/.claude.json` runs to hundreds of kilobytes). Strings and escapes are
/// honoured, so a nested member or a string holding the key's name never matches.
public enum JSONScan {
    /// The raw bytes of `key`'s value in the top-level object of `data`, or nil.
    public static func topLevelValue(_ key: String, in data: Data) -> Data? {
        let name = Array(key.utf8)
        return data.withUnsafeBytes { (bytes: UnsafeRawBufferPointer) -> Data? in
            var index = 0, depth = 0
            var keyStart = -1
            // Where a top-level member's value starts, once its key has been read.
            var pendingKey = false
            while index < bytes.count {
                let byte = bytes[index]
                switch byte {
                case 0x22: // a string
                    let start = index + 1
                    index += 1
                    while index < bytes.count, bytes[index] != 0x22 { index += bytes[index] == 0x5C ? 2 : 1 }
                    guard index < bytes.count else { return nil }
                    if depth == 1, keyStart < 0, !pendingKey {
                        let matches = index - start == name.count && name.indices.allSatisfy { bytes[start + $0] == name[$0] }
                        keyStart = matches ? start : -1
                        pendingKey = true
                    }
                case 0x3A where depth == 1 && pendingKey: // the colon after a top-level key
                    pendingKey = false
                    if keyStart >= 0 { return value(in: bytes, from: index + 1) }
                    keyStart = -1
                case 0x2C where depth == 1:
                    pendingKey = false
                    keyStart = -1
                case 0x7B, 0x5B: depth += 1
                case 0x7D, 0x5D:
                    depth -= 1
                    if depth <= 0 { return nil }
                default: break
                }
                index += 1
            }
            return nil
        }
    }

    /// The value starting at `start` (after whitespace): its bytes up to its end.
    private static func value(in bytes: UnsafeRawBufferPointer, from start: Int) -> Data? {
        var index = start
        while index < bytes.count, [0x20, 0x09, 0x0A, 0x0D].contains(bytes[index]) { index += 1 }
        let begin = index
        var depth = 0
        while index < bytes.count {
            switch bytes[index] {
            case 0x22:
                index += 1
                while index < bytes.count, bytes[index] != 0x22 { index += bytes[index] == 0x5C ? 2 : 1 }
                if depth == 0 { return Data(bytes[begin...min(index, bytes.count - 1)]) }
            case 0x7B, 0x5B: depth += 1
            case 0x7D, 0x5D:
                depth -= 1
                if depth == 0 { return Data(bytes[begin...index]) }
                if depth < 0 { return Data(bytes[begin..<index]) }
            case 0x2C where depth == 0: return Data(bytes[begin..<index])
            default: break
            }
            index += 1
        }
        return depth == 0 && index > begin ? Data(bytes[begin..<index]) : nil
    }
}
