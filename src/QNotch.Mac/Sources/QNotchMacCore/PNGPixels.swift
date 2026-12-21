import CoreGraphics
import Foundation
import zlib

/// The pixels of a PNG as sRGB with straight alpha (spec/picture-themes.md, Pictures). QNotch decodes the file itself, so a
/// color profile or gamma in it is ignored, an animated PNG shows its still picture, and pixel data that does not unpack
/// with its checksum to exactly the size the header says is refused where the system's decoder would draw something.
struct PNGPixels {
    let width: Int, height: Int
    /// Red, green, blue and alpha per pixel, row by row from the top.
    let rgba: [UInt8]

    static let signature: [UInt8] = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]
    static let sRGB = CGColorSpace(name: CGColorSpace.sRGB)!

    static func uint32(_ bytes: [UInt8], _ at: Int) -> Int {
        Int(bytes[at]) << 24 | Int(bytes[at + 1]) << 16 | Int(bytes[at + 2]) << 8 | Int(bytes[at + 3])
    }

    /// Nil when the file is not a whole, undamaged PNG.
    init?(_ data: Data) {
        let png = [UInt8](data)
        guard png.starts(with: Self.signature) else { return nil }
        var packed: [UInt8] = []
        var header: [UInt8] = [], palette: [UInt8] = [], transparency: [UInt8] = []
        var at = Self.signature.count
        while at + 12 <= png.count {
            let length = Self.uint32(png, at)
            guard length <= png.count - at - 12 else { return nil }
            let type = String(decoding: png[at + 4..<at + 8], as: UTF8.self), body = png[at + 8..<at + 8 + length]
            switch type {
            case "IHDR": header = Array(body)
            case "PLTE": palette = Array(body)
            case "tRNS": transparency = Array(body)
            case "IDAT": packed.append(contentsOf: body)
            default: break
            }
            at += 12 + length
            if type == "IEND" { break }
        }
        guard header.count == 13 else { return nil }
        let width = Self.uint32(header, 0), height = Self.uint32(header, 4)
        let depth = Int(header[8]), kind = Int(header[9]), interlaced = header[12] == 1
        let channels: Int
        switch (kind, depth) {
        case (0, 1), (0, 2), (0, 4), (0, 8), (0, 16): channels = 1
        case (2, 8), (2, 16): channels = 3
        case (3, 1), (3, 2), (3, 4), (3, 8): channels = 1
        case (4, 8), (4, 16): channels = 2
        case (6, 8), (6, 16): channels = 4
        default: return nil
        }
        guard width > 0, height > 0, header[10] == 0, header[11] == 0, header[12] <= 1 else { return nil }
        guard kind != 3 || (!palette.isEmpty && palette.count % 3 == 0 && palette.count <= 768) else { return nil }

        // Each line has one byte more than its pixels. An interlaced picture is seven smaller ones.
        let passes = interlaced ? Self.passes : [(0, 0, 1, 1)]
        var want = 0
        for (x, y, dx, dy) in passes {
            let w = (width - x + dx - 1) / dx, h = (height - y + dy - 1) / dy
            if w > 0, h > 0 { want += (1 + (w * depth * channels + 7) / 8) * h }
        }
        guard var lines = Self.inflate(packed, exactly: want) else { return nil }

        var rgba = [UInt8](repeating: 0, count: width * height * 4)
        let step = max(1, depth * channels / 8)
        var offset = 0
        for (x0, y0, dx, dy) in passes {
            let w = (width - x0 + dx - 1) / dx, h = (height - y0 + dy - 1) / dy
            guard w > 0, h > 0 else { continue }
            let row = (w * depth * channels + 7) / 8
            for line in 0..<h {
                let start = offset + line * (row + 1)
                guard Self.unfilter(&lines, filter: lines[start], at: start + 1, count: row, previous: line == 0 ? nil : start + 1 - (row + 1), step: step) else {
                    return nil
                }
                for column in 0..<w {
                    let target = ((y0 + line * dy) * width + x0 + column * dx) * 4
                    Self.pixel(lines, at: start + 1, column: column, depth: depth, kind: kind, palette: palette, transparency: transparency, into: &rgba, target)
                }
            }
            offset += (row + 1) * h
        }
        self.width = width
        self.height = height
        self.rgba = rgba
    }

    private static let passes = [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)]

    /// The zlib stream, checksum included, unpacked to exactly `count` bytes; nil for anything else.
    private static func inflate(_ packed: [UInt8], exactly count: Int) -> [UInt8]? {
        var output = [UInt8](repeating: 0, count: count + 1)
        var stream = z_stream()
        guard inflateInit_(&stream, ZLIB_VERSION, Int32(MemoryLayout<z_stream>.size)) == Z_OK else { return nil }
        defer { inflateEnd(&stream) }
        var input = packed
        let result: Int32 = input.withUnsafeMutableBufferPointer { inputBuffer in
            output.withUnsafeMutableBufferPointer { outputBuffer in
                stream.next_in = inputBuffer.baseAddress
                stream.avail_in = uInt(inputBuffer.count)
                stream.next_out = outputBuffer.baseAddress
                stream.avail_out = uInt(outputBuffer.count)
                var status: Int32
                repeat { status = zlib.inflate(&stream, Z_NO_FLUSH) } while status == Z_OK && stream.avail_out > 0 && stream.avail_in > 0
                return status
            }
        }
        guard result == Z_STREAM_END, Int(stream.total_out) == count else { return nil }
        output.removeLast()
        return output
    }

    /// Undoes one line's filter in place.
    private static func unfilter(_ bytes: inout [UInt8], filter: UInt8, at start: Int, count: Int, previous: Int?, step: Int) -> Bool {
        guard filter <= 4 else { return false }
        guard filter != 0 else { return true }
        for i in 0..<count {
            let a = i >= step ? Int(bytes[start + i - step]) : 0
            let b = previous.map { Int(bytes[$0 + i]) } ?? 0
            let c = i >= step ? previous.map { Int(bytes[$0 + i - step]) } ?? 0 : 0
            let add: Int
            switch filter {
            case 1: add = a
            case 2: add = b
            case 3: add = (a + b) / 2
            default:
                let p = a + b - c, pa = abs(p - a), pb = abs(p - b), pc = abs(p - c)
                add = pa <= pb && pa <= pc ? a : pb <= pc ? b : c
            }
            bytes[start + i] = UInt8(truncatingIfNeeded: Int(bytes[start + i]) + add)
        }
        return true
    }

    /// One pixel of an unfiltered line as straight RGBA.
    private static func pixel(_ line: [UInt8], at start: Int, column: Int, depth: Int, kind: Int, palette: [UInt8], transparency: [UInt8],
                              into rgba: inout [UInt8], _ target: Int) {
        func sample(_ index: Int) -> Int {
            switch depth {
            case 16: return Int(line[start + index * 2]) << 8 | Int(line[start + index * 2 + 1])
            case 8: return Int(line[start + index])
            default:
                let bit = index * depth, byte = Int(line[start + bit / 8])
                return (byte >> (8 - depth - bit % 8)) & ((1 << depth) - 1)
            }
        }
        let top = (1 << depth) - 1
        func eight(_ value: Int) -> UInt8 { UInt8((value * 255 + top / 2) / top) }
        func key(_ index: Int) -> Int? { transparency.count >= index * 2 + 2 ? Int(transparency[index * 2]) << 8 | Int(transparency[index * 2 + 1]) : nil }
        var (r, g, b, a): (UInt8, UInt8, UInt8, UInt8)
        switch kind {
        case 0:
            let v = sample(column)
            (r, g, b, a) = (eight(v), eight(v), eight(v), key(0) == v ? 0 : 255)
        case 2:
            let (vr, vg, vb) = (sample(column * 3), sample(column * 3 + 1), sample(column * 3 + 2))
            let clear = transparency.count >= 6 && key(0) == vr && key(1) == vg && key(2) == vb
            (r, g, b, a) = (eight(vr), eight(vg), eight(vb), clear ? 0 : 255)
        case 3:
            let index = sample(column)
            if index * 3 + 2 < palette.count {
                (r, g, b) = (palette[index * 3], palette[index * 3 + 1], palette[index * 3 + 2])
            } else {
                (r, g, b) = (0, 0, 0)
            }
            a = index < transparency.count ? transparency[index] : 255
        case 4:
            let v = eight(sample(column * 2))
            (r, g, b, a) = (v, v, v, eight(sample(column * 2 + 1)))
        default:
            (r, g, b, a) = (eight(sample(column * 4)), eight(sample(column * 4 + 1)), eight(sample(column * 4 + 2)), eight(sample(column * 4 + 3)))
        }
        rgba[target] = r; rgba[target + 1] = g; rgba[target + 2] = b; rgba[target + 3] = a
    }

    /// Each color multiplied by its alpha, rounded, as it is drawn.
    var premultiplied: [UInt8] {
        var out = rgba
        for i in stride(from: 0, to: out.count, by: 4) where out[i + 3] < 255 {
            let a = Int(out[i + 3])
            for c in 0..<3 { out[i + c] = UInt8((Int(out[i + c]) * a + 127) / 255) }
        }
        return out
    }

    /// The pixels to draw: sRGB, premultiplied, the top row first.
    var image: CGImage? {
        let data = Data(premultiplied)
        guard let provider = CGDataProvider(data: data as CFData) else { return nil }
        return CGImage(width: width, height: height, bitsPerComponent: 8, bitsPerPixel: 32, bytesPerRow: width * 4, space: Self.sRGB,
                       bitmapInfo: CGBitmapInfo(rawValue: CGImageAlphaInfo.premultipliedLast.rawValue), provider: provider, decode: nil,
                       shouldInterpolate: true, intent: .defaultIntent)
    }
}
