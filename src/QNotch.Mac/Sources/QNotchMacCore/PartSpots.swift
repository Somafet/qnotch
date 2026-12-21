import CoreGraphics
import Foundation

/// A card of the Home grid's first row, as a part stands on it or inside it: its sides, its top and bottom edges, its title and what
/// its body shows, in the panel (x from its left side, y down from its top edge).
public struct CardEdge {
    public let left: CGFloat, right: CGFloat, top: CGFloat, bottom: CGFloat
    public let title: CGRect
    private let body: Body

    /// `shows`: what the body shows, asked for only when a part looks for a place inside the card, and then once.
    public init(left: CGFloat, right: CGFloat, top: CGFloat, title: CGRect, bottom: CGFloat = .nan, shows: @escaping () -> [CGRect] = { [] }) {
        self.left = left; self.right = right; self.top = top; self.bottom = bottom; self.title = title
        body = Body(shows)
    }

    /// Its text, pictures, controls and whatever else is drawn in it, but not its own background and frame.
    public var shows: [CGRect] { body.value }

    private final class Body {
        private var make: (() -> [CGRect])?
        private var made: [CGRect] = []
        init(_ make: @escaping () -> [CGRect]) { self.make = make }
        var value: [CGRect] {
            if let make { made = make(); self.make = nil }
            return made
        }
    }
}

/// Where any of a part's pictures has a visible pixel, per point of the part: its place in the panel is the same in every state.
public struct PartShape {
    public let width: Int, height: Int
    private var bits: [Bool]
    init(width: Int, height: Int) { self.width = width; self.height = height; bits = Array(repeating: false, count: width * height) }
    public subscript(x: Int, y: Int) -> Bool {
        get { bits[y * width + x] }
        set { bits[y * width + x] = newValue }
    }

    /// Where its visible pixels are; empty without any.
    public var bounds: CGRect {
        var left = Int.max, top = Int.max, right = -1, bottom = -1
        for y in 0..<height { for x in 0..<width where self[x, y] { left = min(left, x); top = min(top, y); right = max(right, x); bottom = max(bottom, y) } }
        return right < 0 ? .zero : CGRect(x: left, y: top, width: right - left + 1, height: bottom - top + 1)
    }
}

extension PictureTheme {
    /// The visible pixels of all the pictures a part can show: its states', its moves', the pointer's and following's (spec/picture-themes.md, In the panel).
    public func shape(_ index: Int) -> PartShape {
        if let known = shapes[index] { return known }
        let part = parts[index]
        var shape = PartShape(width: part.width, height: part.height)
        for name in part.allPictures.sorted() {
            guard let png = pictures[name]?.png, let pixels = PNGPixels(png) else { continue }
            let w = pixels.width, h = pixels.height, across = max(w, part.width), down = max(h, part.height)
            // A point can have several pixels, and a pixel can be several points.
            for y in 0..<down {
                for x in 0..<across where pixels.rgba[(y * h / down * w + x * w / across) * 4 + 3] != 0 {
                    shape[x * part.width / across, y * part.height / down] = true
                }
            }
        }
        shapes[index] = shape
        return shape
    }

    /// Each part's place in the open panel: `x` as the part counts it from the panel's side, and its top down from the panel's
    /// top edge; nil where it has none or no place fits (spec/picture-themes.md, In the panel). `cards`: the first row's, none
    /// while Home does not show, is scrolled or is being edited. `header`: its texts, tabs and buttons.
    public func spots(panelWidth: CGFloat, cards: [CardEdge], header: [CGRect]) -> [CGPoint?] {
        var inside: [Int?] = []
        return spots(panelWidth: panelWidth, cards: cards, header: header, inside: &inside)
    }

    /// The same, and inside a card where the edge has no room (spec/picture-themes.md, Inside a card). `inside`: where each part
    /// stood inside a card (its left in the panel), which it keeps while it fits there; nil for a part that does not.
    public func spots(panelWidth: CGFloat, cards: [CardEdge], header: [CGRect], inside: inout [Int?]) -> [CGPoint?] {
        var spots = [CGPoint?](repeating: nil, count: parts.count)
        if inside.count != parts.count { inside = [Int?](repeating: nil, count: parts.count) }
        guard !cards.isEmpty else { return spots }
        let width = Int(panelWidth.rounded(.down))
        for (index, part) in parts.enumerated() {
            guard let place = part.panel else { continue }
            let side = part.fromEnd ? width : 0
            let wish = side + place.x
            let shape = shape(index)
            func fits(_ left: Int) -> CGFloat? {
                guard left >= 0, left + part.width <= width else { return nil }
                let middle = CGFloat(left) + CGFloat(part.width) / 2
                guard let card = cards.first(where: { middle >= $0.left && middle < $0.right }) else { return nil }
                let top = card.top + CGFloat(place.y)
                let at = CGPoint(x: CGFloat(left), y: top)
                // A card's controls are in its body, which begins further below its edge than a part reaches (checked).
                guard top >= 0, !Self.covers(shape, at: at, card.title), !header.contains(where: { Self.covers(shape, at: at, $0) }) else { return nil }
                return top
            }
            // Its own place on a card's edge, or the nearest one beside it where it is in nothing's way.
            var spot = Self.nearest(wish, width: width, fits)
            // With no room on the edge: inside a card, where it stood before if it still fits there.
            if spot == nil, place.inside != nil {
                let bounds = shape.bounds
                if let kept = inside[index], let top = insideTop(part, shape, bounds, left: kept, cards: cards, width: width) {
                    spot = (kept, top)
                } else {
                    spot = Self.nearest(wish, width: width) { insideTop(part, shape, bounds, left: $0, cards: cards, width: width) }
                }
                inside[index] = spot?.left
            } else {
                inside[index] = nil
            }
            if let spot { spots[index] = CGPoint(x: CGFloat(spot.left - side), y: spot.top) }
        }
        return spots
    }

    /// Whether the parts that stand inside a card (`inside`, from `spots`) still fit where they stand (`spots`), at the same
    /// height. False: something the card shows would be covered now, or the card moved, and the parts look for their places again.
    public func insideStillFits(panelWidth: CGFloat, cards: [CardEdge], spots: [CGPoint?], inside: [Int?]) -> Bool {
        let width = Int(panelWidth.rounded(.down))
        for (index, kept) in inside.enumerated() where index < parts.count && index < spots.count {
            guard let kept, let spot = spots[index] else { continue }
            let shape = shape(index)
            guard let top = insideTop(parts[index], shape, shape.bounds, left: kept, cards: cards, width: width), abs(top - spot.y) < 0.5 else { return false }
        }
        return true
    }

    /// The place nearest to `wish` where `fits` gives a top: the left one when both are as near.
    static func nearest(_ wish: Int, width: Int, _ fits: (Int) -> CGFloat?) -> (left: Int, top: CGFloat)? {
        for step in 0...max(0, width) {
            if let top = fits(wish - step) { return (wish - step, top) }
            if let top = fits(wish + step) { return (wish + step, top) }
        }
        return nil
    }

    /// The visible pixels of an inside part keep this far from its card's sides and bottom.
    public static let insideMargin: CGFloat = 8

    /// The part's top when its left is at `left` inside a card of the first row, or nil where it does not fit there
    /// (spec/picture-themes.md, Inside a card).
    func insideTop(_ part: ThemePart, _ shape: PartShape, _ bounds: CGRect, left: Int, cards: [CardEdge], width: Int) -> CGFloat? {
        guard let inside = part.panel?.inside, left >= 0, left + part.width <= width else { return nil }
        let x = CGFloat(left)
        guard let card = cards.first(where: { x + bounds.minX >= $0.left + Self.insideMargin && x + bounds.maxX <= $0.right - Self.insideMargin }) else { return nil }
        let top = card.top + CGFloat(inside)
        let at = CGPoint(x: x, y: top)
        // A card whose bottom is not known has no room inside.
        guard top + bounds.maxY <= card.bottom - Self.insideMargin, !Self.covers(shape, at: at, card.title),
              !card.shows.contains(where: { Self.covers(shape, at: at, $0) }) else { return nil }
        return top
    }

    /// Whether a visible pixel of `shape` at `at` (its top left corner) is over `other`.
    static func covers(_ shape: PartShape, at: CGPoint, _ other: CGRect) -> Bool {
        guard !other.isNull, other.width > 0, other.height > 0 else { return false }
        let right = min(shape.width, Int((other.maxX - at.x).rounded(.up))), bottom = min(shape.height, Int((other.maxY - at.y).rounded(.up)))
        let left = max(0, Int((other.minX - at.x).rounded(.down))), top = max(0, Int((other.minY - at.y).rounded(.down)))
        guard left < right, top < bottom else { return false }
        for y in top..<bottom { for x in left..<right where shape[x, y] { return true } }
        return false
    }
}
