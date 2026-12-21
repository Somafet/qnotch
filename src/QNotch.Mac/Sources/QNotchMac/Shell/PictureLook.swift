import AppKit
import QNotchMacCore

// MARK: - States

/// The state the pill is in (spec/picture-themes.md, States): the first true one in the contract's order, with its symbol and
/// text, and the clock. Modules keep their `PillState`s current; this only reads them, and only while a style uses states.
final class PillStates {
    /// Nothing happens, and what is behind every state.
    static let rest = "rest"
    /// A `PillState` that is no state: the clock in the line.
    static let clockID = "clock"
    private static let calendar = "calendar"

    private let registry: Registry<PillState>
    /// Module owners whose segments the user hid: their states are never true.
    private let hidden: () -> Set<String>
    private var following = false, queued = false, song = false
    private var boundary: Timer?
    private var armStep: Timer?
    var nextArmStep: Date? { armStep?.fireDate }
    var showsMediaPart = false {
        didSet { if oldValue != showsMediaPart, Palette.pictures?.parts.contains(where: { $0.media != nil }) == true { refresh() } }
    }
    private lazy var day: DateFormatter = {
        let formatter = DateFormatter()
        formatter.locale = L.dateLocale
        formatter.timeZone = .autoupdatingCurrent
        formatter.setLocalizedDateFormatFromTemplate("EEEMMMd")
        return formatter
    }()
    private(set) var hour: Int?
    private(set) var sessions: [PillSession] = []
    private(set) var playback: PillPlayback?
    private(set) var timerEnded = false
    private(set) var level: PillLevel?
    var nextBoundary: Date? { boundary?.fireDate }
    var detailChanged: (() -> Void)?

    private(set) var state = rest
    private(set) var symbol = calendar
    private(set) var text = ""
    /// "10:24", or empty without one.
    private(set) var clock = ""

    /// Anything above is new; once for everything that changed together.
    var changed: (() -> Void)?
    /// After `changed`: a state began, another song plays, or both.
    var began: ((_ began: Bool, _ song: Bool) -> Void)?

    init(registry: Registry<PillState>, hidden: @escaping () -> Set<String>) {
        self.registry = registry
        self.hidden = hidden
    }

    /// Starts or stops following the modules.
    func follow(_ on: Bool) {
        guard on || following else { return }
        following = on
        if on {
            registry.changed = { [weak self] in self?.hook() }
            hook()
            read()
            return
        }
        registry.changed = nil
        for state in registry.items { state.changed = nil; state.renewed = nil; state.detailChanged = nil }
        boundary?.invalidate()
        boundary = nil
        armStep?.invalidate()
        armStep = nil
        hour = nil
        playback = nil
        timerEnded = false
        sessions = []
        level = nil
        song = false
    }

    deinit { boundary?.invalidate(); armStep?.invalidate() }

    var isFollowing: Bool { following }

    /// The user showed or hid segments: a hidden one's states are never true.
    func refresh() { if following { read() } }

    private func hook() {
        let theme = Palette.pictures
        for state in registry.items {
            let needed = (state.sessions != nil && theme?.pill.content == .agents)
                || (state.playback != nil && theme?.parts.contains { $0.media != nil } == true)
                || (state.level != nil && theme?.level != nil)
            state.detailChanged = needed ? { [weak self] in self?.queue() } : nil
            state.changed = { [weak self] in self?.queue() }
            state.renewed = { [weak self] in self?.song = true; self?.queue() }
        }
        queue()
    }

    /// A song's title and play state come one after the other: read once they have.
    private func queue() {
        guard !queued, following else { return }
        queued = true
        DispatchQueue.main.async { [weak self] in
            guard let self else { return }
            self.queued = false
            if self.following { self.read() }
        }
    }

    private func read() {
        let excluded = hidden()
        let visible = registry.items.filter { !excluded.contains(registry.owner(of: $0.id) ?? "") }
        func find(_ id: String) -> PillState? { visible.first { $0.id == id && $0.on } }
        let now = PictureTheme.states.lazy.compactMap { find($0) }.first
        let next = (state: now?.id ?? Self.rest, symbol: now?.symbol ?? Self.calendar, text: now?.text ?? day.string(from: Date()),
                    clock: find(Self.clockID)?.text ?? "")
        let began = next.state != state
        let song = self.song && next.state == "playing"
        self.song = false
        let sources = visible.filter { $0.detailChanged != nil }
        let cells = sources.first { $0.sessions != nil }?.sessions?() ?? []
        let media = sources.first { $0.playback != nil }?.playback?()
        let ended = media != nil && find("timer-ended") != nil
        let reading = sources.first { $0.level != nil }?.level?()
        let date = Date()
        let hourly = Palette.pictures?.parts.contains { $0.hours != nil } == true
        let currentHour = hourly ? Calendar.current.component(.hour, from: date) : nil
        scheduleBoundary(hourly ? .hour : next.clock.isEmpty ? .day : nil, after: date)

        let lineChanged = next != (state, symbol, text, clock) || cells != sessions
        let details = playback != media || currentHour != hour || timerEnded != ended || reading != level
        (state, symbol, text, clock) = next
        sessions = cells
        (playback, timerEnded, hour, level) = (media, ended, currentHour, reading)
        scheduleArm()
        if lineChanged { changed?() }
        if began || song { self.began?(began, song) }
        if details { detailChanged?() }
    }

    /// When the panel is closed there is no player ticker. Wake once at the nearest whole
    /// degree (or the track end), then interpolate again from the cached local position.
    private func scheduleArm() {
        armStep?.invalidate()
        armStep = nil
        guard showsMediaPart, !timerEnded, let playback, let parts = Palette.pictures?.parts,
              let delay = parts.compactMap({ $0.media.flatMap(playback.nextStep) }).min() else { return }
        let timer = Timer(timeInterval: max(0.1, delay), repeats: false) { [weak self] _ in self?.refresh() }
        RunLoop.main.add(timer, forMode: .common)
        armStep = timer
    }

    /// A single calendar boundary, even with no clock segment. Calendar intervals handle DST and
    /// a clock or time-zone change re-evaluates the deadline.
    private func scheduleBoundary(_ component: Calendar.Component?, after date: Date) {
        let next = component.flatMap { Calendar.current.dateInterval(of: $0, for: date)?.end }
        guard next != boundary?.fireDate else { return }
        boundary?.invalidate()
        boundary = nil
        guard let next else { return }
        let timer = Timer(fire: next, interval: 0, repeats: false) { [weak self] _ in
            self?.boundary = nil
            self?.refresh()
        }
        timer.tolerance = component == .hour ? 0 : 30
        RunLoop.main.add(timer, forMode: .common)
        boundary = timer
    }
}

// MARK: - The line

/// The pill's content with a style that shows one thing at a time (spec/picture-themes.md, The pill): the clock in one view,
/// the symbol and text of the state in another. Beside a camera housing the clock is the left wing and the state the right one.
final class StateLine {
    /// The longest text before it is cut.
    static let maxText: CGFloat = 150

    private let clock = line("", size: 13, weight: .semibold, color: Palette.textPrimary)
    private let state = NSStackView()
    private let icon = NSImageView()
    private let text = line("", size: 12, weight: .medium, color: Palette.textPrimary)

    private let left: NSView
    private let right: NSView
    private var cells: [SessionCell] = []
    private let limit: CGFloat
    private let textWidth: NSLayoutConstraint

    init(agents: Bool = false) {
        clock.identifier = NSUserInterfaceItemIdentifier("state-line-clock")
        state.identifier = NSUserInterfaceItemIdentifier("state-line")
        state.orientation = .horizontal
        state.spacing = 6
        icon.symbolConfiguration = NSImage.SymbolConfiguration(pointSize: 12, weight: .medium)
        text.lineBreakMode = .byTruncatingTail
        text.cell?.truncatesLastVisibleLine = true
        limit = agents ? 100 : Self.maxText
        textWidth = text.widthAnchor.constraint(lessThanOrEqualToConstant: limit)
        textWidth.isActive = true
        [icon, text].forEach(state.addArrangedSubview)
        left = agents ? SessionCell.wrap(clock) : clock
        right = agents ? SessionCell.wrap(state) : state
        if agents { cells = (0..<3).map(SessionCell.init) }
    }

    var leading: [NSView] { [left] + cells.prefix(1).map { $0 as NSView } }
    var trailing: [NSView] { [right] + cells.dropFirst().map { $0 as NSView } }

    /// Cuts the state's text to what `width` leaves for it. A wing drops what is wider than itself (WingFit),
    /// and a long title would take the whole state with it.
    func fit(_ width: CGFloat) {
        // A label measures wider than its width constraint, by the insets on its sides.
        let insets = text.alignmentRectInsets
        let others = right.fittingSize.width - (text.fittingSize.width - insets.left - insets.right)
        let room = min(limit, max(0, floor(width - others)))
        if textWidth.constant != room { textWidth.constant = room }
    }

    /// Keep the first session next to the clock so three can fit beside a camera. With one
    /// session place it on the right, where the state line normally is.
    private func showSessions(_ sessions: [PillSession]) {
        guard !cells.isEmpty else { return }
        let start = sessions.count < 3 ? 1 : 0
        for (index, cell) in cells.enumerated() {
            cell.show(sessions.indices.contains(index - start) ? sessions[index - start] : nil)
        }
        right.isHidden = !sessions.isEmpty
    }

    func show(_ states: PillStates) {
        clock.stringValue = states.clock
        left.isHidden = states.clock.isEmpty
        showSessions(states.sessions)
        // What waits for the user is in the warning color, as in the segments.
        let waits = states.state == "agent-waiting"
        let warning = Palette.isLight ? Palette.status(.systemOrange) : Palette.pictures?.lifted(.systemOrange) ?? .systemOrange
        icon.image = NSImage(systemSymbolName: states.symbol, accessibilityDescription: nil)
        icon.contentTintColor = waits ? warning : Palette.accent
        text.stringValue = states.text
        text.textColor = waits ? warning : Palette.textPrimary
        state.setAccessibilityElement(true)
        state.setAccessibilityLabel(states.text)
    }
}

/// A display-only cell. Keep a check separate from the truncated name and expose the full
/// name and localized status to VoiceOver.
private final class SessionCell: FillView {
    private let label = line("", size: 11, weight: .semibold, color: Palette.textPrimary)
    private let check = symbol("checkmark", size: 9, weight: .bold, color: Palette.textPrimary)

    init(_ index: Int) {
        super.init(radius: 6)
        identifier = NSUserInterfaceItemIdentifier("state-session-\(index)")
        label.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        check.setContentCompressionResistancePriority(.required, for: .horizontal)
        embed(row([check, label], spacing: 2), in: self, inset: Self.padding, fill: true)
        widthAnchor.constraint(lessThanOrEqualToConstant: 50).isActive = true
        setAccessibilityElement(true)
        setAccessibilityRole(.staticText)
    }

    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    private static let padding = NSEdgeInsets(top: 3, left: 6, bottom: 3, right: 6)

    static func wrap(_ view: NSView) -> FillView {
        let cell = FillView(fill: Palette.control, radius: 6)
        cell.frameSlot = "control"
        embed(view, in: cell, inset: padding, fill: true)
        return cell
    }

    func show(_ session: PillSession?) {
        isHidden = session == nil
        guard let session else { return }
        label.stringValue = session.label
        label.textColor = session.waiting ? Palette.onAccent : Palette.textPrimary
        check.isHidden = !session.done
        fill = session.waiting ? Palette.accent : Palette.control
        frameSlot = session.waiting ? "accent" : "control"
        setAccessibilityLabel(session.label + " · " + session.status)
    }
}

extension PictureTheme {
    /// Adjust a system color until it reads on this theme's surfaces.
    func lifted(_ color: NSColor) -> NSColor {
        guard let rgb = color.usingColorSpace(.sRGB) else { return color }
        let c = NotchTheme.Color(red: Int((rgb.redComponent * 255).rounded()), green: Int((rgb.greenComponent * 255).rounded()),
                                 blue: Int((rgb.blueComponent * 255).rounded()))
        return Palette.color(lifted(c))
    }
}

// MARK: - Frames

/// A frame's picture cut into nine pieces and drawn at an element's size (spec/picture-themes.md, Frames). Drawn once per size
/// and state; the result is kept by the element's layer.
enum FrameArt {
    enum Tint { case hover(CGFloat), pressed }

    /// The frame at `size` points, in device pixels; nil when it cannot draw.
    static func image(_ frame: ThemeFrame, picture: CGImage, size: CGSize, scale: CGFloat, tint: Tint? = nil) -> CGImage? {
        let width = Int((size.width * scale).rounded()), height = Int((size.height * scale).rounded())
        guard width > 0, height > 0,
              let context = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                                      space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
        context.interpolationQuality = .high
        let s = CGFloat(frame.scale), pw = CGFloat(picture.width), ph = CGFloat(picture.height)
        let (l, t, r, b) = (CGFloat(frame.left), CGFloat(frame.top), CGFloat(frame.right), CGFloat(frame.bottom))
        // Smaller than its slices together: all four shrink by the same factor, so a corner keeps its shape.
        var shrink: CGFloat = 1
        if l + r > size.width { shrink = min(shrink, size.width / (l + r)) }
        if t + b > size.height { shrink = min(shrink, size.height / (t + b)) }
        func px(_ points: CGFloat) -> Int { Int((points * shrink * scale).rounded()) }
        // Rounding two half-pixel corners independently would draw the center pixel twice.
        let dl = px(l), dt = px(t)
        let dr = min(width - dl, px(r)), db = min(height - dt, px(b))
        // Source columns and rows in the picture's pixels, destination ones in the element's.
        let sourceX = [0, l * s, pw - r * s, pw], sourceY = [0, t * s, ph - b * s, ph]
        let targetX = [0, dl, width - dr, width], targetY = [0, dt, height - db, height]
        func pieces(_ from: Int, _ to: Int, middle: Bool, repeats: Bool, source: CGFloat) -> [(Int, Int)] {
            guard middle, repeats, source > 0 else { return [(from, to)] }
            let length = CGFloat(to - from) / scale, own = source / s
            let count = max(1, Int((length / own).rounded()))
            return (0..<count).map { (from + (to - from) * $0 / count, from + (to - from) * ($0 + 1) / count) }
        }
        for row in 0..<3 {
            for column in 0..<3 {
                let source = CGRect(x: sourceX[column], y: sourceY[row], width: sourceX[column + 1] - sourceX[column], height: sourceY[row + 1] - sourceY[row])
                guard source.width > 0, source.height > 0, let crop = picture.cropping(to: source) else { continue }
                for (x0, x1) in pieces(targetX[column], targetX[column + 1], middle: column == 1, repeats: frame.repeatAcross, source: source.width) {
                    for (y0, y1) in pieces(targetY[row], targetY[row + 1], middle: row == 1, repeats: frame.repeatDown, source: source.height) {
                        guard x1 > x0, y1 > y0 else { continue }
                        // The context counts from the bottom; the frame from the top.
                        context.draw(crop, in: CGRect(x: x0, y: height - y1, width: x1 - x0, height: y1 - y0))
                    }
                }
            }
        }
        if let tint {
            // Mixed toward white or black, keeping the picture's transparency.
            context.setBlendMode(.sourceAtop)
            switch tint {
            case .hover(let amount): context.setFillColor(CGColor(gray: 1, alpha: amount))
            case .pressed: context.setFillColor(CGColor(gray: 0, alpha: PictureTheme.press))
            }
            context.fill(CGRect(x: 0, y: 0, width: width, height: height))
        }
        return context.makeImage()
    }

    /// A grip's own size: the picture at its scale, at most 24 (checked when it is read).
    static func thumbSize(_ frame: ThemeFrame, picture: CGImage) -> CGSize {
        CGSize(width: CGFloat(picture.width) / CGFloat(frame.scale), height: CGFloat(picture.height) / CGFloat(frame.scale))
    }
}

/// A layer that wears a frame: draws it again only when the element's size, scale or state changes.
final class FrameLayerCache {
    private var key: (CGSize, CGFloat, String, ObjectIdentifier?)?
    /// A slider's grip: its own size, centered on the app's grip, not in place of its size.
    private var thumb: CALayer?

    /// Puts the frame on `layer`; false (and nothing changed) when the slot has no frame now.
    @discardableResult
    func apply(_ slot: String, to layer: CALayer, size: CGSize, scale: CGFloat, tint: FrameArt.Tint? = nil) -> Bool {
        guard let (frame, picture) = Palette.frame(slot) else {
            clear(layer)
            return false
        }
        let state = tint.map { "\($0)" } ?? "rest"
        let next = (size, scale, slot + state, ObjectIdentifier(picture))
        if let key, key.0 == next.0, key.1 == next.1, key.2 == next.2, key.3 == next.3 { return true }
        key = next
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        if slot == "thumb" {
            let own = FrameArt.thumbSize(frame, picture: picture)
            let art = thumb ?? CALayer()
            if art.superlayer !== layer { layer.addSublayer(art) }
            thumb = art
            art.frame = CGRect(x: (size.width - own.width) / 2, y: (size.height - own.height) / 2, width: own.width, height: own.height)
            art.contents = FrameArt.image(frame, picture: picture, size: own, scale: scale, tint: tint)
            art.contentsGravity = .resize
            art.contentsScale = scale
            layer.contents = nil
        } else {
            layer.contents = FrameArt.image(frame, picture: picture, size: size, scale: scale, tint: tint)
            layer.contentsGravity = .resize
            layer.contentsScale = scale
        }
        CATransaction.commit()
        return true
    }

    /// The frame at this size and state, the same image while nothing changes; nil when the slot has no frame now.
    private var drawn: CGImage?
    func image(_ slot: String, size: CGSize, scale: CGFloat, tint: FrameArt.Tint? = nil) -> CGImage? {
        guard let (frame, picture) = Palette.frame(slot) else { key = nil; drawn = nil; return nil }
        let next = (size, scale, slot + (tint.map { "\($0)" } ?? "rest"), ObjectIdentifier(picture))
        if let key, key.0 == next.0, key.1 == next.1, key.2 == next.2, key.3 == next.3, let drawn { return drawn }
        key = next
        drawn = FrameArt.image(frame, picture: picture, size: size, scale: scale, tint: tint)
        return drawn
    }

    func clear(_ layer: CALayer) {
        guard key != nil else { return }
        key = nil
        layer.contents = nil
        thumb?.removeFromSuperlayer()
        thumb = nil
    }
}

// MARK: - Parts

/// Draws a picture theme's parts over one notch (spec/picture-themes.md, Parts). Each layer gets a picture once per state or
/// step; after that only its place and opacity change. It takes no clicks: what is under a hanging part is the pill's window.
final class PartsView: NSView {
    private var theme: PictureTheme?
    weak var states: PillStates?
    weak var covers: PictureCovers?
    private var layers: [CALayer] = []
    private var arms: [Int: PictureArm] = [:]
    private var placed = false
    private var pixelScale: CGFloat { window?.backingScaleFactor ?? 2 }

    override func viewDidChangeBackingProperties() {
        super.viewDidChangeBackingProperties()
        if theme?.version == 4 { draw() }
    }
    private var state = PillStates.rest
    /// The one timer of a move, and per part when its picture changes: milliseconds from the start, and the picture (nil: the
    /// state's own, after the last step).
    private var move: Timer?
    private var timeline: [[(at: Int, picture: String?)]] = []
    private var elapsed = 0

    override init(frame: NSRect) {
        super.init(frame: frame)
        wantsLayer = true
        setAccessibilityElement(false)
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    override func hitTest(_ point: NSPoint) -> NSView? { nil }
    override var isFlipped: Bool { false }

    var count: Int { layers.count }

    /// The theme whose parts show; nil removes them.
    func show(_ theme: PictureTheme?) {
        guard theme !== self.theme else { return }
        stopMove()
        self.theme = theme
        if let states { state = states.state }
        if theme == nil { covers?.show(nil) }
        arms.values.forEach { $0.remove() }
        arms.removeAll()
        placed = false
        layers.forEach { $0.removeFromSuperlayer() }
        layers = (theme?.parts ?? []).map { _ in
            let part = CALayer()
            part.contentsGravity = .resize
            part.minificationFilter = .trilinear
            part.magnificationFilter = .linear
            layer?.addSublayer(part)
            return part
        }
        draw()
    }

    /// A state began, another song plays, or both: the pictures change and a move plays when the part has one.
    func set(state: String, began: Bool, song: Bool) {
        guard let theme else { return }
        self.state = state
        stopMove()
        // With reduced motion there are no moves; the picture just changes.
        if Motion.enabled {
            timeline = theme.parts.map { part in
                let steps = song ? part.moves[PictureTheme.song] ?? (began ? part.moves[state] : nil) : began ? part.moves[state] : nil
                guard let steps, !steps.isEmpty else { return [] }
                var at = 0
                var line: [(at: Int, picture: String?)] = []
                for step in steps { line.append((at, step.picture)); at += step.ms }
                return line + [(at, nil)]
            }
            if timeline.contains(where: { !$0.isEmpty }) { tick(at: 0); return }
        }
        draw()
    }

    private func tick(at time: Int) {
        guard theme != nil else { return }
        elapsed = time
        draw()
        guard let next = timeline.flatMap({ $0.map(\.at) }).filter({ $0 > time }).min() else { stopMove(); return }
        let timer = Timer(timeInterval: Double(next - time) / 1000, repeats: false) { [weak self] _ in self?.tick(at: next) }
        RunLoop.main.add(timer, forMode: .common)
        move = timer
    }

    private func stopMove() {
        move?.invalidate()
        move = nil
        timeline = []
    }

    /// Whether a move is playing (for checks: none is left after one).
    var isMoving: Bool { move != nil }

    /// Refresh detail without starting, stopping or rewinding an in-progress move.
    func draw() {
        guard let theme else { return }
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        for (index, part) in theme.parts.enumerated() {
            let step = timeline.isEmpty ? nil : timeline[index].last { $0.at <= elapsed }?.picture
            let name = step ?? part.picture(for: state, hour: states?.hour)
            let base = name.flatMap { theme.pictures[$0]?.image }
            let size = CGSize(width: part.width, height: part.height)
            let layer = layers[index]
            if let media = part.media, let arm = theme.pictures[media.arm]?.image, let base {
                let mirror = covers != nil && theme.parts.firstIndex(where: { $0.media != nil }) == index
                // Composite before shrinking. The panel's large artwork can be 200 points at 2x.
                let scale = max(pixelScale * 2, mirror ? 400 / max(size.width, size.height) : 0)
                let playback = states?.playback, ended = states?.timerEnded == true
                let degrees = media.degrees(playing: playback?.playing == true && !ended, fraction: playback?.fraction)
                let pose = Motion.moves ? PictureArm.Pose(image: arm, size: size, pivot: media.pivot, degrees: degrees) : nil
                let image = PictureMedia.image(part: part, media: media, base: base, arm: pose == nil ? arm : nil,
                                               playback: playback, ended: ended, scale: scale)
                layer.contents = image.map { PictureRaster.sample($0, size: size, scale: pixelScale) }
                layer.bounds.size = size
                let overlay = arms[index] ?? PictureArm()
                arms[index] = overlay
                overlay.show(pose, on: layer, animated: layer.opacity > 0 && Motion.moves)
                if mirror { covers?.show(playback == nil ? nil : image, pose: playback == nil ? nil : pose) }
            } else if theme.version == 4, let base {
                layer.contents = PictureRaster.sample(base, size: size, scale: pixelScale)
            } else {
                layer.contents = base
                arms[index]?.remove()
            }
        }
        CATransaction.commit()
    }

    /// Puts the parts on the pill, or in the open panel. `pill`: the collapsed surface in this view's coordinates. `panel`: the
    /// open surface while the panel shows, with each part's place in it (`PictureTheme.spots`): a part without one fades with
    /// the pill's content. `shown`: false on the thin line, the game bar and the drop screen. `spring`: the panel's own
    /// movement, nil to change places at once.
    func place(pill: CGRect, panel: (rect: CGRect, spots: [CGPoint?])?, shown: Bool,
               spring: (response: CGFloat, dampingRatio: CGFloat)?, fades: Bool, openFraction: CGFloat? = nil) {
        guard let theme else { return }
        let scale = window?.backingScaleFactor ?? 2
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        for (index, part) in theme.parts.enumerated() {
            let layer = layers[index]
            var frame = Self.frame(part, pill: pill)
            var opacity: Float = shown ? 1 : 0
            if let panel {
                if index < panel.spots.count, let spot = panel.spots[index] {
                    let side = part.fromEnd ? panel.rect.maxX : panel.rect.minX
                    frame.origin = CGPoint(x: side + spot.x, y: panel.rect.maxY - spot.y - frame.height)
                } else {
                    opacity = 0
                }
            }
            if !part.onPill {
                if panel == nil { opacity = 0 }
                // During the fade out, leave it exactly where it stood on the card.
                if opacity == 0, placed { frame = layer.frame }
            }
            // On whole pixels, so the picture stays sharp.
            frame.origin = CGPoint(x: (frame.minX * scale).rounded() / scale, y: (frame.minY * scale).rounded() / scale)
            let from = (position: layer.presentation()?.position ?? layer.position, opacity: layer.presentation()?.opacity ?? layer.opacity)
            let wasPlaced = placed && layer.frame.size == frame.size
            layer.frame = frame
            layer.contentsScale = scale
            layer.opacity = opacity
            if part.onPill, let spring, wasPlaced, from.position != layer.position, opacity > 0 || from.opacity > 0 {
                let move = Motion.spring("position", response: spring.response, dampingRatio: spring.dampingRatio)
                move.fromValue = NSValue(point: from.position)
                move.toValue = NSValue(point: layer.position)
                layer.add(move, forKey: "move")
            } else {
                layer.removeAnimation(forKey: "move")
            }
            if !part.onPill {
                layer.removeAnimation(forKey: "fade")
                if shown, fades, Motion.moves, let spring, wasPlaced, from.opacity != opacity {
                    let start = openFraction ?? (opacity > 0 ? 0 : 1)
                    layer.add(Self.panelFade(from: start, to: CGFloat(opacity), spring: spring), forKey: "fade")
                }
            } else if fades, wasPlaced, from.opacity != opacity {
                let fade = CABasicAnimation(keyPath: "opacity")
                fade.fromValue = from.opacity
                fade.toValue = opacity
                // Out with the pill's content as the panel opens; back with it once the pill shows again.
                fade.duration = opacity == 0 ? 0.12 : 0.24
                if opacity > 0, panel == nil { fade.beginTime = CACurrentMediaTime() + 0.1; fade.fillMode = .backwards }
                layer.add(fade, forKey: "fade")
            } else {
                layer.removeAnimation(forKey: "fade")
            }
        }
        placed = true
        CATransaction.commit()
    }

    /// Sample the panel's own unit spring, including a reversal from its displayed height.
    /// The last 30 percent of its travel reveals the artwork. No independent fade clock.
    static func panelFade(from: CGFloat, to: CGFloat, spring: (response: CGFloat, dampingRatio: CGFloat)) -> CAKeyframeAnimation {
        let fade = CAKeyframeAnimation(keyPath: "opacity")
        fade.duration = Motion.spring("opacity", response: spring.response, dampingRatio: spring.dampingRatio).duration
        let count = max(1, Int(ceil(fade.duration * 120)))
        let ratio = spring.dampingRatio
        let frequency = sqrt(max(0, 1 - ratio * ratio))
        fade.values = (0...count).map { i -> CGFloat in
            if i == count { return to }
            let t = 2 * CGFloat.pi * fade.duration * CGFloat(i) / (spring.response * CGFloat(count))
            let response = frequency == 0 ? 1 + t : cos(frequency * t) + ratio / frequency * sin(frequency * t)
            let open = to + (from - to) * exp(-ratio * t) * response
            return min(1, max(0, (open - 0.7) / 0.3))
        }
        return fade
    }

    /// Whether `point` (in this view's coordinates) is on a visible pixel of a part where it stands now.
    func covers(_ point: CGPoint) -> Bool {
        guard let theme else { return false }
        for (index, layer) in layers.enumerated() where layer.opacity > 0 && layer.frame.contains(point) {
            let shape = theme.shape(index)
            let x = Int((point.x - layer.frame.minX) * CGFloat(shape.width) / layer.frame.width)
            let y = Int((layer.frame.maxY - point.y) * CGFloat(shape.height) / layer.frame.height)
            if (0..<shape.width).contains(x), (0..<shape.height).contains(y), shape[x, y] { return true }
        }
        return false
    }

    /// A part's place beside a pill, in the pill's coordinates (y up): `x` from its end, `y` down from its top edge.
    static func frame(_ part: ThemePart, pill: CGRect) -> CGRect {
        let side = part.fromEnd ? pill.maxX : pill.minX
        return CGRect(x: side + CGFloat(part.x), y: pill.maxY - CGFloat(part.y) - CGFloat(part.height), width: CGFloat(part.width), height: CGFloat(part.height))
    }

    /// Where the parts reach around a pill, for the window that has to hold them.
    static func bounds(_ theme: PictureTheme?, pill: CGRect) -> CGRect? {
        theme?.parts.filter(\.onPill).map { frame($0, pill: pill) }.reduce(nil) { ($0 ?? $1).union($1) }
    }

    /// Where a part is drawn now, and how opaque (for checks).
    func at(_ index: Int) -> (frame: CGRect, opacity: Float, picture: Any?) {
        (layers[index].frame, layers[index].opacity, layers[index].contents)
    }
}

// MARK: - What a card shows

extension CardView {
    /// What the card's body shows, placed by `place` (a view and a rect in it to where the part counts it): text, pictures,
    /// controls and whatever else is drawn there, cut to the card. Not the card's own background and frame
    /// (spec/picture-themes.md, Inside a card). Windows walks its visual tree the same way.
    func shows(_ place: (NSView, NSRect) -> CGRect) -> [CGRect] {
        guard let content else { return [] }
        var found: [CGRect] = []
        func add(_ rect: CGRect, _ within: CGRect) {
            let cut = rect.intersection(within)
            if !cut.isNull, cut.width > 0, cut.height > 0 { found.append(cut) }
        }
        func walk(_ view: NSView, _ within: CGRect) {
            // Its own setting: what holds the card may not show yet while the panel opens.
            if view.isHidden || view.alphaValue == 0 || view.layer?.opacity == 0 { return }
            let own = place(view, view.bounds)
            // A label is its text; any other control counts whole, also where it is clear: it takes the pointer there.
            if let label = view as? NSTextField, !label.isEditable, !label.isSelectable, !label.drawsBackground, !label.isBezeled, !label.isBordered {
                add(place(label, Self.textRect(label)), within)
                return
            }
            if view is NSControl || Self.showsBackground(view) {
                add(own, within)
                return
            }
            var within = within
            if view is NSClipView || view.layer?.masksToBounds == true { within = within.intersection(own) }
            // Pictures, shapes and drawings: what the view draws itself, and the layers it adds without a view.
            if Self.drawsItself(view) { add(own, within) }
            for child in view.subviews { walk(child, within) }
        }
        walk(content, place(self, bounds))
        return found
    }

    /// Where a label's text is: as wide and as high as it needs, at the side it is aligned to, at the top.
    private static func textRect(_ label: NSTextField) -> NSRect {
        let b = label.bounds
        let size = label.cell?.cellSize(forBounds: b) ?? b.size
        let w = min(b.width, size.width), h = min(b.height, size.height)
        let trailing = label.userInterfaceLayoutDirection == .rightToLeft
        let x: CGFloat
        switch label.alignment {
        case .center: x = (b.width - w) / 2
        case .right: x = b.width - w
        case .left: x = 0
        default: x = trailing ? b.width - w : 0
        }
        return NSRect(x: x, y: label.isFlipped ? 0 : b.height - h, width: w, height: h)
    }

    /// A filled or outlined view: its whole frame shows, and what is on it is part of it.
    private static func showsBackground(_ view: NSView) -> Bool {
        if let fill = view as? FillView {
            return fill.isFramed || (fill.fill?.alphaComponent ?? 0) > 0 || (fill.stroke?.alphaComponent ?? 0) > 0
        }
        if view is NSVisualEffectView || view is NSBox { return true }
        guard let layer = view.layer else { return false }
        return (layer.backgroundColor?.alpha ?? 0) > 0 || layer.borderWidth > 0 && (layer.borderColor?.alpha ?? 0) > 0
    }

    /// The view draws something itself: its class (not AppKit's) draws, it holds a picture, or it has layers without a view
    /// that draw. A plain container draws nothing.
    private static func drawsItself(_ view: NSView) -> Bool {
        if view is FillView { return false } // its fill is a background, above
        if overrides(view, #selector(NSView.draw(_:))) || view.wantsUpdateLayer && overrides(view, #selector(NSView.updateLayer)) { return true }
        guard let layer = view.layer else { return false }
        if type(of: view) == NSView.self, layer.contents != nil { return true }
        let ofViews = Set(view.subviews.compactMap { $0.layer.map(ObjectIdentifier.init) })
        func draws(_ layer: CALayer) -> Bool {
            guard !layer.isHidden, layer.opacity > 0 else { return false }
            if layer.contents != nil || (layer.backgroundColor?.alpha ?? 0) > 0 || layer.borderWidth > 0 { return true }
            if let shape = layer as? CAShapeLayer, shape.path != nil { return true }
            if let text = layer as? CATextLayer, text.string != nil { return true }
            if layer is CAGradientLayer { return true }
            return layer.sublayers?.contains(where: draws) ?? false
        }
        return layer.sublayers?.contains { !ofViews.contains(ObjectIdentifier($0)) && draws($0) } ?? false
    }

    /// Whether the view's class, or one of its own between it and AppKit, gives the method another body than AppKit does.
    private static func overrides(_ view: NSView, _ selector: Selector) -> Bool {
        var appKit: AnyClass = type(of: view)
        while !NSStringFromClass(appKit).hasPrefix("NS") && !NSStringFromClass(appKit).hasPrefix("_NS"), let up = class_getSuperclass(appKit) { appKit = up }
        guard let mine = class_getInstanceMethod(type(of: view), selector), let theirs = class_getInstanceMethod(appKit, selector) else { return false }
        return method_getImplementation(mine) != method_getImplementation(theirs)
    }
}
