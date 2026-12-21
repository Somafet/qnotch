import XCTest
import zlib
@testable import QNotchMacCore

/// Reading picture themes and version 2 collections (spec/picture-themes.md, Checks: Fixtures and Readable).
final class PictureThemeTests: XCTestCase {
    private let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().deletingLastPathComponent()
        .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
    private var fixtures: URL { root.appendingPathComponent("tests/fixtures/themes") }
    private var blocks: URL { fixtures.appendingPathComponent("pictures/valid/blocks.qnotchpack") }

    private func cases(_ key: String) throws -> [[String: Any]] {
        let all = try XCTUnwrap(JSONSerialization.jsonObject(with: Data(contentsOf: fixtures.appendingPathComponent("pictures/cases.json"))) as? [String: Any])
        return try XCTUnwrap(all[key] as? [[String: Any]])
    }

    func testEveryPictureFixtureReadsAsListed() throws {
        var listed: [String] = []
        for entry in try cases("valid") {
            let file = try XCTUnwrap(entry["file"] as? String)
            listed.append(file)
            let bytes = try Data(contentsOf: fixtures.appendingPathComponent("pictures/" + file))
            let collection = try ThemeCollection(data: bytes)
            XCTAssertNil(ThemeCollection.problem(in: bytes), file)
            XCTAssertTrue(collection.prepare(), file)
            let expected = try XCTUnwrap(entry["themes"] as? [[String: Any]])
            let got = collection.themes.map { [String($0.version), $0.name, String($0.pictures?.pictures.count ?? 0),
                                               String($0.pictures?.parts.count ?? 0), String($0.pictures?.frames.count ?? 0)] }
            let want = expected.map { t in ["version", "name", "pictures", "parts", "frames"].map { "\(t[$0] ?? "")" } }
            XCTAssertEqual(got, want, file)
            for theme in collection.themes {
                if let pictures = theme.pictures {
                    XCTAssertNil(theme.glass, file)
                    XCTAssertFalse(pictures.pictures.values.contains { $0.isDecoded }, "\(file): stays decoded without being shown")
                } else {
                    XCTAssertNotNil(theme.glass, file)
                }
            }
            XCTAssertEqual(collection.installed, bytes, "\(file) would be installed as other bytes")
        }
        for entry in try cases("invalid") {
            let file = try XCTUnwrap(entry["file"] as? String)
            listed.append(file)
            let problem = ThemeCollection.problem(in: try Data(contentsOf: fixtures.appendingPathComponent("pictures/" + file)))
            XCTAssertEqual(problem?.error.code, entry["error"] as? String, file)
            XCTAssertEqual(problem?.at, entry["at"] as? String, file)
        }
        let present = try ["valid", "invalid"].flatMap { kind in
            try FileManager.default.contentsOfDirectory(atPath: fixtures.appendingPathComponent("pictures/" + kind).path)
                .filter { !$0.hasPrefix(".") }.map { kind + "/" + $0 }
        }
        XCTAssertEqual(listed.sorted(), present.sorted(), "a picture fixture is not in pictures/cases.json, or is listed twice")
    }

    /// The authors' check prints what the fixtures expect: `OK`, or the code and the place.
    func testTheCheckNamesTheFirstProblemAndItsPlace() throws {
        let pictures = fixtures.appendingPathComponent("pictures")
        XCTAssertEqual(ThemeCheck.check(blocks), "OK")
        XCTAssertEqual(ThemeCheck.check(pictures.appendingPathComponent("invalid/second-entry.qnotchpack")), "collection at themes[1].opacity")
        XCTAssertEqual(ThemeCheck.check(pictures.appendingPathComponent("invalid/no-name.qnotchpack")), "collection")
        XCTAssertEqual(ThemeCheck.check(pictures.appendingPathComponent("invalid/missing.qnotchpack")), "read")
        XCTAssertEqual(ThemeCheck.check(fixtures.appendingPathComponent("valid/plain.qnotchtheme")), "OK")
    }

    /// `QNOTCH_CHECK_THEME=My.qnotchpack swift test --filter PictureThemeTests/testCheckAFile` prints the first problem of a file.
    func testCheckAFile() throws {
        guard let path = ProcessInfo.processInfo.environment["QNOTCH_CHECK_THEME"] else { throw XCTSkip("QNOTCH_CHECK_THEME is not set") }
        print("check-theme: " + ThemeCheck.check(URL(fileURLWithPath: path)))
    }

    /// Version 2 has its own limit, version 1 keeps the old one.
    func testSizeLimitsFollowTheVersion() throws {
        func padded(_ url: URL, _ length: Int) throws -> ThemeError? {
            var bytes = try Data(contentsOf: url)
            bytes.append(Data(repeating: UInt8(ascii: " "), count: length - bytes.count))
            do { _ = try ThemeCollection(data: bytes); return nil } catch { return error as? ThemeError }
        }
        XCTAssertNil(try padded(blocks, 8 * 1024 * 1024))
        XCTAssertEqual(try padded(blocks, 8 * 1024 * 1024 + 1), .tooLarge)
        let one = fixtures.appendingPathComponent("packs/valid/one.qnotchpack")
        XCTAssertNil(try padded(one, 65536))
        XCTAssertEqual(try padded(one, 65537), .tooLarge)
    }

    /// A picture theme is never a theme file of its own.
    func testAPictureThemeIsNoThemeFile() throws {
        let object = try XCTUnwrap(JSONSerialization.jsonObject(with: Data(contentsOf: blocks)) as? [String: Any])
        let theme = try XCTUnwrap((object["themes"] as? [Any])?.first)
        XCTAssertThrowsError(try NotchTheme(data: JSONSerialization.data(withJSONObject: theme)))
        // Small enough for a theme file, it is still from a newer version.
        var small = try XCTUnwrap(theme as? [String: Any])
        small["pictures"] = nil; small["parts"] = nil; small["frames"] = nil
        XCTAssertThrowsError(try NotchTheme(data: JSONSerialization.data(withJSONObject: small))) { XCTAssertEqual($0 as? ThemeError, .newerVersion) }
    }

    func testTheExampleReadsAsTheContractSays() throws {
        let theme = try XCTUnwrap(ThemeCollection(data: Data(contentsOf: blocks)).themes.first)
        let pictures = try XCTUnwrap(theme.pictures)
        XCTAssertEqual(theme.version, 3)
        XCTAssertEqual(pictures.pill, PillPlan(line: true, start: 0, end: 48))
        let part = try XCTUnwrap(pictures.parts.first)
        XCTAssertEqual([part.x, part.y, part.width, part.height], [-60, 6, 44, 44])
        XCTAssertTrue(part.fromEnd)
        XCTAssertEqual(part.picture(for: "timer-ended"), "block-up")
        XCTAssertEqual(part.picture(for: "playing"), "block", "a state that is not listed shows rest")
        XCTAssertEqual(part.moves["song"]?.map(\.ms), [120, 60, 120])
        XCTAssertEqual(part.moves["click"]?.map(\.picture), ["block-up", "block"], "an event's sequence")
        XCTAssertEqual(part.panel, ThemePart.Place(x: -180, y: -34))
        XCTAssertNil(part.panel?.inside, "the example never stands inside a card")
        XCTAssertEqual(part.pointer, ["over": "block-up"])
        XCTAssertEqual(part.follow, ["slider": "block-up"])
        XCTAssertEqual(part.allPictures, ["block", "block-up"])
        // The limits: inside a card at 48, 16 steps and 3000 ms, every pointer key and both ways to follow.
        let limits = try XCTUnwrap(ThemeCollection(data: Data(contentsOf: fixtures.appendingPathComponent("pictures/valid/limits.qnotchpack"))).themes.first?.pictures)
        let first = try XCTUnwrap(limits.parts.first)
        XCTAssertEqual(first.panel?.inside, PictureTheme.maxInside)
        XCTAssertEqual(Set(first.pointer.keys), Set(PictureTheme.pointerKeys))
        XCTAssertEqual(Set(first.follow.keys), Set(PictureTheme.followKeys))
        XCTAssertTrue(first.moves.values.contains { $0.count == PictureTheme.maxSteps && $0.reduce(0) { $0 + $1.ms } == PictureTheme.maxMoveMs })
        XCTAssertTrue(PictureTheme.events.allSatisfy { first.moves[$0] != nil }, "every event")
        XCTAssertEqual(pictures.frames["card"], ThemeFrame(picture: "card", scale: 2, left: 16, top: 16, right: 16, bottom: 16, repeatAcross: true, repeatDown: false))
        XCTAssertTrue(pictures.prepare())
        XCTAssertTrue(pictures.pictures.values.allSatisfy(\.isDecoded), "the theme that shows keeps its pictures decoded")
        pictures.release()
        XCTAssertFalse(pictures.pictures.values.contains { $0.isDecoded })
        // Status colors on the brighter card are lifted until they reach 4.5:1 on all four surfaces.
        let danger = NotchTheme.Color(red: 0xE8, green: 0x11, blue: 0x23)
        XCTAssertTrue(pictures.surfaces.allSatisfy { pictures.lifted(danger).contrast($0) >= 4.5 })
    }

    // MARK: Every kind of PNG

    /// Every color type, depth and interlace is decoded to the pixels it holds, and one changed byte in the pixel data is found.
    func testEveryKindOfPNGIsReadAndADamagedOneIsNot() throws {
        let text = try String(contentsOf: fixtures.appendingPathComponent("pictures/valid/limits.qnotchpack"), encoding: .utf8)
        let object = try XCTUnwrap(JSONSerialization.jsonObject(with: Data(text.utf8)) as? [String: Any])
        let name = String(repeating: "x", count: 24) // nothing uses this one
        let own = try XCTUnwrap(((object["themes"] as? [[String: Any]])?.first?["pictures"] as? [String: String])?[name])
        func problem(_ png: [UInt8]) -> ThemeCollection.Problem? {
            ThemeCollection.problem(in: Data(text.replacingOccurrences(of: "\"\(name)\": \"\(own)\"", with: "\"\(name)\": \"\(Data(png).base64EncodedString())\"").utf8))
        }
        var random = SystemRandomNumberGenerator()
        for (kind, depth) in [(0, 1), (0, 2), (0, 4), (0, 8), (0, 16), (2, 8), (2, 16), (3, 1), (3, 4), (3, 8), (4, 8), (4, 16), (6, 8), (6, 16)] {
            for (width, height) in [(1, 1), (3, 2), (9, 7), (13, 5), (64, 33)] {
                for interlaced in [false, true] {
                    let channels = [0: 1, 2: 3, 3: 1, 4: 2, 6: 4][kind]!
                    let samples = (0..<width * height * channels).map { _ in Int.random(in: 0..<(kind == 3 ? 2 : 1 << depth), using: &random) }
                    let png = Self.encode(width: width, height: height, kind: kind, depth: depth, samples: samples, interlaced: interlaced)
                    let what = "a PNG of color type \(kind), depth \(depth), \(width) x \(height), interlaced \(interlaced)"
                    XCTAssertNil(problem(png), what)
                    let decoded = try XCTUnwrap(PNGPixels(Data(png)), what)
                    XCTAssertEqual(decoded.rgba, Self.expected(kind: kind, depth: depth, samples: samples), what)
                    // The last bytes of the pixel data are its checksum.
                    var damaged = png
                    damaged[damaged.count - 12 - 4 - 1] ^= 0x55
                    XCTAssertEqual(problem(damaged)?.error, .collection, "\(what) with a changed byte is used")
                }
            }
        }
    }

    /// The palette of the encoded indexed pictures: black and a dark gray, the second half see-through.
    private static let palette: [UInt8] = [0, 0, 0, 8, 8, 8], paletteAlpha: [UInt8] = [255, 128]

    private static func expected(kind: Int, depth: Int, samples: [Int]) -> [UInt8] {
        let top = (1 << depth) - 1
        func eight(_ v: Int) -> UInt8 { UInt8((v * 255 + top / 2) / top) }
        switch kind {
        case 0: return samples.flatMap { [eight($0), eight($0), eight($0), 255] }
        case 2: return stride(from: 0, to: samples.count, by: 3).flatMap { [eight(samples[$0]), eight(samples[$0 + 1]), eight(samples[$0 + 2]), 255] }
        case 3: return samples.flatMap { [palette[$0 * 3], palette[$0 * 3 + 1], palette[$0 * 3 + 2], paletteAlpha[$0]] }
        case 4: return stride(from: 0, to: samples.count, by: 2).flatMap { [eight(samples[$0]), eight(samples[$0]), eight(samples[$0]), eight(samples[$0 + 1])] }
        default: return samples.map(eight)
        }
    }

    /// A PNG written plainly: every line with filter Up after the first (None), so unfiltering is checked too.
    private static func encode(width: Int, height: Int, kind: Int, depth: Int, samples: [Int], interlaced: Bool) -> [UInt8] {
        let channels = [0: 1, 2: 3, 3: 1, 4: 2, 6: 4][kind]!
        let passes = interlaced ? [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)] : [(0, 0, 1, 1)]
        var raw: [UInt8] = []
        for (x0, y0, dx, dy) in passes {
            let w = (width - x0 + dx - 1) / dx, h = (height - y0 + dy - 1) / dy
            guard w > 0, h > 0 else { continue }
            var previous: [UInt8]?
            for line in 0..<h {
                var bits: [UInt8] = []
                var accumulator = 0, filled = 0
                for column in 0..<w {
                    let pixel = (y0 + line * dy) * width + x0 + column * dx
                    for c in 0..<channels {
                        let v = samples[pixel * channels + c]
                        if depth == 16 { bits += [UInt8(v >> 8), UInt8(v & 0xFF)]; continue }
                        if depth == 8 { bits.append(UInt8(v)); continue }
                        accumulator = accumulator << depth | v
                        filled += depth
                        if filled == 8 { bits.append(UInt8(accumulator)); accumulator = 0; filled = 0 }
                    }
                }
                if filled > 0 { bits.append(UInt8(accumulator << (8 - filled))) }
                if let previous {
                    raw.append(2)
                    raw += zip(bits, previous).map { $0 &- $1 }
                } else {
                    raw.append(0)
                    raw += bits
                }
                previous = bits
            }
        }
        var packedSize = compressBound(uLong(raw.count))
        var packed = [UInt8](repeating: 0, count: Int(packedSize))
        _ = compress(&packed, &packedSize, raw, uLong(raw.count))
        packed.removeLast(packed.count - Int(packedSize))
        func chunk(_ type: String, _ body: [UInt8]) -> [UInt8] {
            let typed = Array(type.utf8) + body
            let crc = UInt32(crc32(0, typed, uInt(typed.count)))
            return be(body.count) + typed + be(Int(crc))
        }
        func be(_ v: Int) -> [UInt8] { [UInt8(v >> 24 & 0xFF), UInt8(v >> 16 & 0xFF), UInt8(v >> 8 & 0xFF), UInt8(v & 0xFF)] }
        var png = PNGPixels.signature
        png += chunk("IHDR", be(width) + be(height) + [UInt8(depth), UInt8(kind), 0, 0, interlaced ? 1 : 0])
        if kind == 3 { png += chunk("PLTE", palette) + chunk("tRNS", paletteAlpha) }
        png += chunk("IDAT", packed) + chunk("IEND", [])
        return png
    }
}
