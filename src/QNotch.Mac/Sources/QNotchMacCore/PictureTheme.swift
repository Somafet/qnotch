import CoreGraphics
import Foundation

/// What the collapsed pill shows and the room it keeps at its ends (spec/picture-themes.md, The pill).
public struct PillPlan: Equatable {
    public enum Content: String { case segments, line, agents, keys }
    public let content: Content
    public let start: Int, end: Int
    public var line: Bool { content == .line || content == .agents }
    init(content: Content, start: Int, end: Int) {
        self.content = content; self.start = start; self.end = end
    }

    init(line: Bool, start: Int, end: Int) {
        self.init(content: line ? .line : .segments, start: start, end: end)
    }
    public static let usual = PillPlan(line: false, start: 0, end: 0)
}

/// One step of a move: a picture, and how long it shows in milliseconds.
public struct MoveStep: Equatable {
    public let picture: String, ms: Int
}

/// A picture that sits on the notch (spec/picture-themes.md, Parts).
public struct ThemePart: Equatable {
    /// `x` counts from the right end of the pill, not the left one.
    public let fromEnd: Bool
    public let onPill: Bool
    public let x: Int, y: Int, width: Int, height: Int
    /// State to picture name.
    public let pictures: [String: String]
    /// State or event to a sequence.
    public let moves: [String: [MoveStep]]
    /// Its place in the open panel, from the panel's side and from the top edge of a Home card. Nil: not in the panel.
    public let panel: Place?
    /// Pictures for where the pointer is in the open panel, by `PictureTheme.pointerKeys`.
    public let pointer: [String: String]
    /// Pictures for following a slider or a dragged card, by `PictureTheme.followKeys`.
    public let follow: [String: String]

    /// Local-hour substitutes for the resting picture, or a media composition.
    public let hours: [String]?
    public let media: Media?

    public struct Media: Equatable {
        public let arm: String
        public let cover: CGRect
        public let pivot: CGPoint
        public let parked: Int, start: Int, end: Int

        public func degrees(playing: Bool, fraction: Double?) -> Double {
            guard playing else { return Double(parked) }
            return Double(start) + Double(end - start) * min(1, max(0, fraction ?? 0))
        }
    }

    public init(fromEnd: Bool, x: Int, y: Int, width: Int, height: Int, pictures: [String: String], moves: [String: [MoveStep]] = [:],
                panel: Place? = nil, onPill: Bool = true, pointer: [String: String] = [:], follow: [String: String] = [:],
                hours: [String]? = nil, media: Media? = nil) {
        self.fromEnd = fromEnd; self.x = x; self.y = y; self.width = width; self.height = height
        self.pictures = pictures; self.moves = moves; self.panel = panel; self.pointer = pointer; self.follow = follow
        self.hours = hours; self.media = media; self.onPill = onPill
    }

    /// `inside`: where the edge has no room, it stands inside a card, its top this far below the card's top edge. Nil: never inside.
    public struct Place: Equatable {
        public let x: Int, y: Int, inside: Int?
        public init(x: Int, y: Int, inside: Int? = nil) { self.x = x; self.y = y; self.inside = inside }
    }

    /// A named non-rest state wins over the local hour. Without hours, use rest as before.
    public func picture(for state: String, hour: Int? = nil) -> String? {
        if state != "rest", let own = pictures[state] { return own }
        if let hours {
            let index = hour ?? Calendar.current.component(.hour, from: Date())
            if hours.indices.contains(index) { return hours[index] }
        }
        return pictures["rest"]
    }

    /// Every picture it can show: its place in the panel is the same with each of them.
    public var allPictures: Set<String> {
        var names = Set(pictures.values).union(moves.values.flatMap { $0.map(\.picture) }).union(pointer.values).union(follow.values)
        if let hours { names.formUnion(hours) }
        if let media { names.insert(media.arm) }
        return names
    }
}

/// A picture in place of something the app draws (spec/picture-themes.md, Frames). The slices are in points.
public struct ThemeFrame: Equatable {
    public let picture: String
    public let scale: Int
    public let left: Int, top: Int, right: Int, bottom: Int
    public let repeatAcross: Bool, repeatDown: Bool
}

/// A PNG of a theme. Its size is known from the header; it is decoded when something draws it.
public final class ThemePicture {
    public let png: Data
    public let width: Int, height: Int
    private var decoded: CGImage?

    init(png: Data, width: Int, height: Int) { self.png = png; self.width = width; self.height = height }

    public var isDecoded: Bool { decoded != nil }

    /// The picture as sRGB with premultiplied alpha. Nil when the PNG is damaged.
    public var image: CGImage? {
        if let decoded { return decoded }
        decoded = PNGPixels(png).flatMap { $0.width == width && $0.height == height ? $0.image : nil }
        return decoded
    }

    func release() { decoded = nil }

    /// The picture in small, for a tile in Settings, and not kept here. Nil when the PNG is damaged.
    public func small(width target: Int) -> CGImage? {
        guard let full = decoded ?? PNGPixels(png)?.image else { return nil }
        guard target < width else { return full }
        let scaled = max(1, target), high = max(1, Int((Double(height) * Double(scaled) / Double(width)).rounded()))
        guard let context = CGContext(data: nil, width: scaled, height: high, bitsPerComponent: 8, bytesPerRow: 0,
                                      space: PNGPixels.sRGB, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
        context.interpolationQuality = .high
        context.draw(full, in: CGRect(x: 0, y: 0, width: scaled, height: high))
        return context.makeImage()
    }
}

/// What a picture theme adds to its colors (spec/picture-themes.md): its own text colors, pictures, what the pill shows,
/// the parts on the notch and the frames. Data only. Reading checks all of it but the pixels, which `prepare()` decodes and
/// checks before the theme shows for the first time.
public final class PictureTheme {
    public static let maxPictures = 32, maxSide = 2048, maxPixels = 4_194_304, maxParts = 4, maxRoom = 120, maxPart = 160,
                      maxHang = 24, maxSteps = 16, maxStepMs = 1000, maxMoveMs = 3000, maxInside = 48, maxSlice = 64, maxThumb = 24
    /// The pill's own margins left and right of its content, and its height, as the file's limits count them.
    public static let marginStart = 16, marginEnd = 18, pillHeight = 38
    static let panelWidth = 720

    /// The states, the first true one being the state now (spec/picture-themes.md, States).
    public static let states = ["agent-waiting", "timer-ended", "battery-low", "timer", "cpu-high", "agent-working", "playing", "paused", "rest"]
    /// The move for another song while one plays.
    public static let song = "song"
    /// What else can play a move (spec/picture-themes.md, Events).
    public static let events = [song, "panel-opened", "panel-closed", "edit-started", "edit-ended", "pointer-in", "pointer-out", "pointer-move",
                                "click", "click-2", "click-3", "click-4", "click-5", "charger-in", "charger-out", "agent-done", "muted", "unmuted",
                                "headphones-in", "headphones-out"]
    /// The pointer's pictures, in the order that settles a tie (spec/picture-themes.md, Pointer).
    public static let pointerKeys = ["pressed", "over", "left", "right", "above", "below", "above-left", "above-right", "below-left", "below-right"]
    public static let followKeys = ["slider", "card"]

    /// The frames, and how far text stands at least from each edge and from a corner (both ways added up); nil: no text.
    public static let slots: [String: (edge: Int, corner: Int)?] = [
        "card": (12, 24), "control": (4, 18), "accent": (4, 18), "field": (6, 14), "tabs": (4, 18), "track": nil, "fill": nil, "thumb": nil
    ]
    /// How far a frame is mixed toward white under the pointer, and toward black while pressed.
    public static let cardHover = 0.04, hover = 0.08, press = 0.10
    /// Text on an accent.
    public static let ink = NotchTheme.Color(red: 0x0B, green: 0x0B, blue: 0x0D)

    static let keys = ["version", "name", "top", "bottom", "card", "border", "accent", "opacity", "text", "textSecondary", "textTertiary"]

    public struct Level: Equatable {
        public let fill: NotchTheme.Color, edge: NotchTheme.Color
    }

    public let version: Int
    public let light: Bool, rounded: Bool
    public let level: Level?
    public var onAccent: NotchTheme.Color { light ? .white : Self.ink }
    public let text: NotchTheme.Color, textSecondary: NotchTheme.Color, textTertiary: NotchTheme.Color
    public let pictures: [String: ThemePicture]
    /// The names of `pictures` in file order.
    public let pictureNames: [String]
    public let pill: PillPlan
    public let parts: [ThemePart]
    public let frames: [String: ThemeFrame]
    /// The slots of `frames` in file order.
    public let frameSlots: [String]
    /// Everything that can be behind text: the background's two ends over a white window, a card, and a card under the pointer.
    public let surfaces: [NotchTheme.Color]

    init(version: Int, light: Bool, rounded: Bool, level: Level?,
         text: NotchTheme.Color, textSecondary: NotchTheme.Color, textTertiary: NotchTheme.Color, pictures: [(String, ThemePicture)], pill: PillPlan,
         parts: [ThemePart], frames: [(String, ThemeFrame)], surfaces: [NotchTheme.Color]) {
        self.version = version; self.light = light; self.rounded = rounded; self.level = level
        self.text = text; self.textSecondary = textSecondary; self.textTertiary = textTertiary
        self.pictures = Dictionary(uniqueKeysWithValues: pictures); pictureNames = pictures.map(\.0)
        self.pill = pill; self.parts = parts
        self.frames = Dictionary(uniqueKeysWithValues: frames); frameSlots = frames.map(\.0)
        self.surfaces = surfaces
    }

    /// The first picture of a part to show for its tile and its fit: its `rest`, else its first.
    public func tilePicture() -> ThemePicture? {
        guard let part = parts.first else { return nil }
        let name = part.pictures["rest"] ?? PictureTheme.states.lazy.compactMap { part.pictures[$0] }.first
        return name.flatMap { pictures[$0] }
    }

    /// `color`, mixed toward the readable extreme in steps of 0.05 until it reaches 4.5:1 on every surface.
    public func lifted(_ color: NotchTheme.Color) -> NotchTheme.Color {
        let target: NotchTheme.Color = light ? .black : .white
        for step in 0..<20 {
            let lifted = step == 0 ? color : color.mix(target, Double(step) * 0.05)
            if surfaces.allSatisfy({ lifted.contrast($0) >= 4.5 }) { return lifted }
        }
        return target
    }

    // MARK: Reading

    /// A rule was broken at this place of the file. It never reaches the user: the app says only that the file cannot be used.
    struct Broken: Error { let at: String }

    /// One picture theme object. Throws `Broken` at the first problem.
    static func read(_ value: ThemeJSON, at: String) throws -> NotchTheme {
        let root = Node(value, at)
        let version = try root["version"].number(3, 4)
        let extraKeys = version == 4 ? ["appearance", "typeface", "level"] : []
        let theme = try root.object(keys + ["pictures", "pill", "parts", "frames"] + extraKeys, needed: keys)
        guard let name = theme["name"].text, NotchTheme.isName(name) else { throw theme["name"].broken }
        let light = theme.has("appearance"), rounded = theme.has("typeface")
        if light { _ = try theme["appearance"].choice("light") }
        if rounded { _ = try theme["typeface"].choice("rounded") }
        let opacity = try theme["opacity"].number(85, 100)
        guard !(light || theme.has("level")) || opacity == 100 else { throw theme["opacity"].broken }
        let top = try theme["top"].color(), bottom = try theme["bottom"].color(), card = try theme["card"].color()
        let border = try theme["border"].color(), accent = try theme["accent"].color()
        guard light || (border.red <= 96 && border.green <= 96 && border.blue <= 128) else { throw theme["border"].broken }

        // Every possible background, including the pool under a translucent frame.
        func overWhite(_ c: NotchTheme.Color) -> NotchTheme.Color { NotchTheme.Color.white.mix(c, Double(opacity) / 100) }
        var surfaces = [overWhite(top), overWhite(bottom)]
        var level: Level?
        if theme.has("level") {
            guard !light else { throw theme["level"].broken }
            let keys = ["fill", "edge"]
            let pool = try theme["level"].object(keys, needed: keys)
            let colors = try Level(fill: pool["fill"].color(), edge: pool["edge"].color())
            surfaces += [colors.fill, colors.edge]
            level = colors
        }
        surfaces += [card, card.mix(.white, cardHover)]
        func readable(_ key: String) throws -> NotchTheme.Color {
            let c = try theme[key].color()
            guard surfaces.allSatisfy({ (c.luminance < $0.luminance) == light && c.contrast($0) >= 4.5 }) else { throw theme[key].broken }
            return c
        }
        let text = try readable("text"), secondary = try readable("textSecondary"), tertiary = try readable("textTertiary")
        _ = try readable("accent")
        guard light ? accent.contrast(.white) >= 4.5 : NotchTheme.isAccent(accent) else { throw theme["accent"].broken }

        var pictures: [(String, ThemePicture)] = []
        if theme.has("pictures") {
            var pixels = 0
            for (key, node) in try theme["pictures"].entries(1, maxPictures) {
                guard isPictureName(key) else { throw node.broken }
                guard let picture = png(node.text) else { throw node.broken }
                pixels += picture.width * picture.height
                guard pixels <= maxPixels else { throw node.broken }
                pictures.append((key, picture))
            }
        }
        let names = Set(pictures.map(\.0))
        func picture(_ node: Node) throws -> String {
            guard let key = node.text, names.contains(key) else { throw node.broken }
            return key
        }

        var pill = PillPlan.usual
        if theme.has("pill") {
            let p = try theme["pill"].object(["content", "start", "end"])
            var content = PillPlan.Content.segments
            if p.has("content") {
                guard let choice = PillPlan.Content(rawValue: p["content"].text ?? ""), version == 4 || choice == .line || choice == .segments else { throw p["content"].broken }
                content = choice
            }
            pill = PillPlan(content: content,
                            start: try p.has("start") ? p["start"].number(0, maxRoom) : 0, end: try p.has("end") ? p["end"].number(0, maxRoom) : 0)
        }

        var parts: [ThemePart] = []
        if theme.has("parts") {
            for node in try theme["parts"].items(1, maxParts) {
                let partKeys = ["from", "x", "y", "width", "height", "pictures", "moves", "panel", "pointer", "follow"]
                let p = try node.object(partKeys + (version == 4 ? ["hours", "media", "pill"] : []),
                                        needed: ["from", "x", "y", "width", "height", "pictures"])
                let end = try p["from"].choice("start", "end") == 1
                let width = try p["width"].number(1, maxPart), height = try p["height"].number(1, maxPart)
                let onPill: Bool
                if let value = p["pill"].value {
                    guard case .bool(let flag) = value else { throw p["pill"].broken }
                    onPill = flag
                } else { onPill = true }
                // A panel-only part still obeys the absolute bounds, without reserving any pill room.
                let room = onPill ? (end ? pill.end : pill.start) : maxRoom
                let x = try end ? p["x"].number(-(room + marginEnd), maxHang - width) : p["x"].number(-maxHang, room + marginStart - width)
                let y = try p["y"].number(0, pillHeight + maxHang - height)
                var states: [String: String] = [:]
                for (key, node) in try p["pictures"].entries(1, Self.states.count) {
                    guard Self.states.contains(key) else { throw node.broken }
                    states[key] = try picture(node)
                }
                var moves: [String: [MoveStep]] = [:]
                if p.has("moves") {
                    for (key, move) in try p["moves"].entries(1, Self.states.count + events.count) {
                        guard events.contains(key) || Self.states.contains(key) else { throw move.broken }
                        var steps: [MoveStep] = []
                        for step in try move.items(1, maxSteps) {
                            let pair = try step.items(2, 2)
                            steps.append(MoveStep(picture: try picture(pair[0]), ms: try pair[1].number(30, maxStepMs)))
                        }
                        guard steps.reduce(0, { $0 + $1.ms }) <= maxMoveMs else { throw move.broken }
                        moves[key] = steps
                    }
                }
                var panel: ThemePart.Place?
                if p.has("panel") {
                    let place = try p["panel"].object(["x", "y", "inside"], needed: ["x", "y"])
                    panel = ThemePart.Place(x: try end ? place["x"].number(-panelWidth, -width) : place["x"].number(0, panelWidth - width),
                                            y: try place["y"].number(-panelWidth, min(0, maxHang - height)),
                                            inside: try place.has("inside") ? place["inside"].number(0, maxInside) : nil)
                }
                guard onPill || panel != nil else { throw p["pill"].broken }
                func named(_ key: String, _ keys: [String]) throws -> [String: String] {
                    var named: [String: String] = [:]
                    guard p.has(key) else { return named }
                    for (k, node) in try p[key].entries(1, keys.count) {
                        guard keys.contains(k) else { throw node.broken }
                        named[k] = try picture(node)
                    }
                    return named
                }
                let pointer = try named("pointer", pointerKeys), follow = try named("follow", followKeys)
                if !follow.isEmpty, panel == nil { throw p["follow"].broken }
                let hours = try p.has("hours") ? p["hours"].items(24, 24).map(picture) : nil
                var media: ThemePart.Media?
                if p.has("media") {
                    let node = p["media"]
                    guard hours == nil, states["rest"] != nil, panel == nil, pointer.isEmpty, follow.isEmpty else { throw node.broken }
                    let keys = ["arm", "cover", "pivot", "angles"]
                    _ = try node.object(keys, needed: keys)
                    let arm = try picture(node["arm"])
                    let c = try node["cover"].items(3, 3)
                    let radius = try c[2].number(1, min(width, height) / 2)
                    let cx = try c[0].number(radius, width - radius), cy = try c[1].number(radius, height - radius)
                    let cover = CGRect(x: cx - radius, y: cy - radius, width: radius * 2, height: radius * 2)
                    let xy = try node["pivot"].items(2, 2)
                    let pivot = try CGPoint(x: xy[0].number(0, width), y: xy[1].number(0, height))
                    let angles = try node["angles"].items(3, 3).map { try $0.number(-180, 180) }
                    media = ThemePart.Media(arm: arm, cover: cover, pivot: pivot, parked: angles[0], start: angles[1], end: angles[2])
                }
                parts.append(ThemePart(fromEnd: end, x: x, y: y, width: width, height: height, pictures: states, moves: moves, panel: panel, onPill: onPill,
                                       pointer: pointer, follow: follow, hours: hours, media: media))
            }
        }

        var frames: [(String, ThemeFrame)] = []
        if theme.has("frames") {
            let sizes = Dictionary(uniqueKeysWithValues: pictures.map { ($0.0, ($0.1.width, $0.1.height)) })
            for (slot, node) in try theme["frames"].entries(1, slots.count) {
                guard slots.keys.contains(slot) else { throw node.broken }
                let thumb = slot == "thumb"
                let f = try node.object(thumb ? ["picture", "scale"] : ["picture", "scale", "slice", "across", "down"], needed: ["picture"])
                let name = try picture(f["picture"])
                let (w, h) = sizes[name] ?? (0, 0)
                let scale = try f.has("scale") ? f["scale"].number(1, 4) : 2
                if thumb, w > maxThumb * scale || h > maxThumb * scale { throw f["picture"].broken }
                let slice = try f.has("slice") ? f["slice"].items(4, 4).map { try $0.number(0, maxSlice) } : [0, 0, 0, 0]
                if (slice[0] + slice[2]) * scale >= w || (slice[1] + slice[3]) * scale >= h { throw (f.has("slice") ? f["slice"] : f["picture"]).broken }
                frames.append((slot, ThemeFrame(picture: name, scale: scale, left: slice[0], top: slice[1], right: slice[2], bottom: slice[3],
                                                repeatAcross: try f.has("across") && f["across"].choice("stretch", "repeat") == 1,
                                                repeatDown: try f.has("down") && f["down"].choice("stretch", "repeat") == 1)))
            }
        }

        let extra = PictureTheme(version: version, light: light, rounded: rounded, level: level,
                                 text: text, textSecondary: secondary, textTertiary: tertiary, pictures: pictures, pill: pill, parts: parts,
                                 frames: frames, surfaces: surfaces)
        return NotchTheme(name: name, top: top, bottom: bottom, card: card, border: border, accent: accent, opacity: opacity, pictures: extra)
    }

    static func isPictureName(_ s: String) -> Bool {
        let bytes = Array(s.utf8)
        func lower(_ b: UInt8) -> Bool { (UInt8(ascii: "a")...UInt8(ascii: "z")).contains(b) }
        return (1...24).contains(bytes.count) && lower(bytes[0])
            && bytes.allSatisfy { lower($0) || (UInt8(ascii: "0")...UInt8(ascii: "9")).contains($0) || $0 == UInt8(ascii: "-") }
    }

    /// A PNG in standard base64 with padding: the signature, whole chunks from IHDR to IEND, and a size within the limits. Nothing is decoded.
    static func png(_ base64: String?) -> ThemePicture? {
        guard let base64, base64.utf8.count % 4 == 0, isBase64(base64), let bytes = Data(base64Encoded: base64) else { return nil }
        let png = [UInt8](bytes)
        guard png.starts(with: PNGPixels.signature) else { return nil }
        var width = 0, height = 0
        var at = PNGPixels.signature.count
        while true {
            guard png.count - at >= 12 else { return nil }
            let length = PNGPixels.uint32(png, at)
            guard length <= png.count - at - 12 else { return nil }
            let type = Array(png[at + 4..<at + 8])
            if at == PNGPixels.signature.count {
                guard type == Array("IHDR".utf8), length == 13 else { return nil }
                width = PNGPixels.uint32(png, at + 8)
                height = PNGPixels.uint32(png, at + 12)
                guard (1...maxSide).contains(width), (1...maxSide).contains(height) else { return nil }
            } else if type == Array("IHDR".utf8) { return nil } // the size is checked once, so a second header cannot say another
            at += 12 + length
            if type == Array("IEND".utf8) { return at == png.count ? ThemePicture(png: bytes, width: width, height: height) : nil }
        }
    }

    /// Only the standard alphabet, and `=` only as the padding at the end.
    private static func isBase64(_ text: String) -> Bool {
        let bytes = Array(text.utf8)
        var padding = 0
        for byte in bytes {
            if byte == UInt8(ascii: "=") {
                padding += 1
                continue
            }
            guard padding == 0 else { return false }
            switch byte {
            case UInt8(ascii: "A")...UInt8(ascii: "Z"), UInt8(ascii: "a")...UInt8(ascii: "z"), UInt8(ascii: "0")...UInt8(ascii: "9"),
                 UInt8(ascii: "+"), UInt8(ascii: "/"): continue
            default: return false
            }
        }
        return padding <= 2
    }

    /// One value of the file and where it is.
    struct Node {
        let value: ThemeJSON?
        let at: String
        init(_ value: ThemeJSON?, _ at: String) { self.value = value; self.at = at }

        var broken: Broken { Broken(at: at) }
        var text: String? { if case .string(let text)? = value { return text }; return nil }

        subscript(key: String) -> Node {
            guard case .object(let entries)? = value else { return Node(nil, at + "." + key) }
            return Node(entries.first { $0.key == key }?.value, at + "." + key)
        }

        func has(_ key: String) -> Bool {
            guard case .object(let entries)? = value else { return false }
            return entries.contains { $0.key == key }
        }

        /// An object with no other keys than these and with every needed one.
        func object(_ keys: [String], needed: [String] = []) throws -> Node {
            guard case .object(let entries)? = value else { throw broken }
            for entry in entries where !keys.contains(entry.key) { throw Broken(at: at + "." + entry.key) }
            for key in needed where !has(key) { throw Broken(at: at + "." + key) }
            return self
        }

        /// An object used as a list of named values.
        func entries(_ min: Int, _ max: Int) throws -> [(String, Node)] {
            guard case .object(let entries)? = value, (min...max).contains(entries.count) else { throw broken }
            return entries.map { ($0.key, Node($0.value, at + "." + $0.key)) }
        }

        func items(_ min: Int, _ max: Int) throws -> [Node] {
            guard case .array(let items)? = value, (min...max).contains(items.count) else { throw broken }
            return items.enumerated().map { Node($0.element, "\(at)[\($0.offset)]") }
        }

        func color() throws -> NotchTheme.Color {
            guard let text, let color = NotchTheme.Color(text) else { throw broken }
            return color
        }

        func number(_ min: Int, _ max: Int) throws -> Int {
            guard case .number(let n)? = value, n.isFinite, n == n.rounded(.down), n >= Double(min), n <= Double(max) else { throw broken }
            return Int(n)
        }

        func choice(_ values: String...) throws -> Int {
            guard let index = values.firstIndex(of: text ?? "") else { throw broken }
            return index
        }
    }

    // MARK: Pixels

    private var checked: (ready: Bool, at: String?)?
    /// Each part's visible pixels, once.
    var shapes: [Int: PartShape] = [:]

    /// Decodes every picture and checks that text stays readable on the frames, once. False: this theme cannot show.
    @discardableResult
    public func prepare() -> Bool { problem() == nil }

    /// The first problem with the pixels, as a place in the theme (`frames.card`), for authors' tools and checks; nil when it can show.
    public func problem() -> String? {
        if let checked {
            // Ready once: the pictures come back from the file's bytes when the theme shows again.
            if checked.ready { for name in pictureNames { _ = pictures[name]?.image } }
            return checked.at
        }
        var at: String?
        for name in pictureNames where pictures[name]?.image == nil {
            at = "pictures." + name
            break
        }
        if at == nil {
            for slot in frameSlots {
                guard let frame = frames[slot], let room = Self.slots[slot] ?? nil else { continue }
                if !isReadable(slot, frame, edge: room.edge, corner: room.corner) { at = "frames." + slot; break }
            }
        }
        checked = (at == nil, at)
        if at != nil { release() }
        return at
    }

    /// Another style shows: the decoded pictures go. They come back from the file's bytes when they are needed.
    public func release() {
        pictures.values.forEach { $0.release() }
    }

    /// Every pixel that text can stand on, over whatever can be behind it, also under the pointer and while pressed.
    func isReadable(_ slot: String, _ frame: ThemeFrame, edge: Int, corner: Int) -> Bool {
        guard let picture = pictures[frame.picture], let pixels = PNGPixels(picture.png) else { return false }
        let (w, h, s) = (pixels.width, pixels.height, frame.scale)
        // What is between the slices is drawn as large as the element, so only the edges and the corners can be out of the text's way.
        func edgeOf(_ slice: Int) -> Int { min(slice, edge) * s }
        func isCorner(_ x: Int, _ y: Int) -> Bool {
            let far = Int.max / 4
            let across = x < frame.left * s ? x : x >= w - frame.right * s ? w - 1 - x : far
            let down = y < frame.top * s ? y : y >= h - frame.bottom * s ? h - 1 - y : far
            return across + down < corner * s
        }
        let left = edgeOf(frame.left), top = edgeOf(frame.top), right = w - edgeOf(frame.right), bottom = h - edgeOf(frame.bottom)
        let texts = slot == "accent" ? [onAccent] : [text, textSecondary, textTertiary]
        let behind = slot == "card" ? Array(surfaces.dropLast(2)) : surfaces
        let faces: [(NotchTheme.Color, Double)]
        switch slot {
        case "card": faces = [(.white, 0), (.white, Self.cardHover)]
        case "field": faces = [(.white, 0), (.white, Self.hover)]
        default: faces = [(.white, 0), (.white, Self.hover), (.black, Self.press)]
        }
        let rgba = pixels.premultiplied
        var last: UInt32?
        guard top < bottom, left < right else { return true }
        for y in top..<bottom {
            for x in left..<right {
                let i = (y * w + x) * 4
                let pixel = UInt32(rgba[i]) | UInt32(rgba[i + 1]) << 8 | UInt32(rgba[i + 2]) << 16 | UInt32(rgba[i + 3]) << 24
                if pixel == last { continue } // most pictures have long runs of one color
                if isCorner(x, y) { continue }
                last = pixel
                let clear = 255 - Int(rgba[i + 3])
                for b in behind {
                    func over(_ premultiplied: UInt8, _ under: Int) -> Int { min(255, Int(premultiplied) + (under * clear + 127) / 255) }
                    let seen = NotchTheme.Color(red: over(rgba[i], b.red), green: over(rgba[i + 1], b.green), blue: over(rgba[i + 2], b.blue))
                    for (to, t) in faces {
                        let face = t == 0 ? seen : seen.mix(to, t)
                        for text in texts where text.contrast(face) < 4.5 { return false }
                    }
                    if clear == 0 { break }
                }
            }
        }
        return true
    }
}

extension PictureTheme: Equatable {
    public static func == (a: PictureTheme, b: PictureTheme) -> Bool { a === b }
}
