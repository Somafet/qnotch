import AppKit
import QNotchMacCore

/// The Style row of Settings, Appearance (spec/themes.md, Settings: Style): the label with Export and Import, a tile per
/// style, and the last error. It changes in place, so a choice never takes the keyboard focus away.
final class StylePicker: NSView {
    private let tiles = StyleTiles()
    let exportButton: NSButton
    let importButton: NSButton
    private let problem = label("", size: 11)
    private let problemRow: NSView
    /// Why Liquid Glass cannot show while it is selected (spec/themes.md, Liquid Glass (macOS)).
    private let reasonLine = label("", size: 11, color: .secondaryLabelColor)

    /// `width`: the settings group's width.
    init(width: CGFloat, choose: @escaping (String) -> Void, importing: @escaping () -> Void, exporting: @escaping () -> Void) {
        exportButton = actionButton(L.t("settings.appearance.style.export"), size: .regular, exporting)
        exportButton.identifier = NSUserInterfaceItemIdentifier("style-export")
        importButton = actionButton(L.t("settings.appearance.style.import"), size: .regular, importing)
        importButton.identifier = NSUserInterfaceItemIdentifier("style-import")
        problem.identifier = NSUserInterfaceItemIdentifier("style-error")
        problem.preferredMaxLayoutWidth = width - 48
        problemRow = row([symbol("exclamationmark.triangle.fill", size: 11, color: .systemRed), problem], spacing: 6)
        problemRow.isHidden = true
        reasonLine.identifier = NSUserInterfaceItemIdentifier("liquid-glass-reason")
        reasonLine.preferredMaxLayoutWidth = width - 28
        reasonLine.isHidden = true
        super.init(frame: .zero)
        tiles.choose = choose
        let header = row([label(L.t("settings.appearance.style"), size: 13), spacer(), exportButton, importButton], spacing: 8)
        let stack = column([header, tiles, problemRow, reasonLine], spacing: 8)
        stack.detachesHiddenViews = true
        embed(stack, in: self, inset: NSEdgeInsets(top: 10, left: 14, bottom: 10, right: 14), fill: true)
        tiles.columns = max(1, Int((width - 28 + StyleTiles.gap) / (StyleTile.preview.width + StyleTiles.gap)))
        for view in [header, tiles] { view.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true }
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    /// `custom`: the imported style, nil without one. `collection`: the installed collection's themes, in order. `liquidReason`:
    /// why Liquid Glass cannot show, while it is selected.
    func show(_ style: String, custom: NotchTheme?, collection: [NotchTheme] = [], canExport: Bool = true, liquidReason: LiquidGlass.Reason? = nil) {
        exportButton.isHidden = style == NotchTheme.defaultStyle || style == LiquidGlass.style || !canExport
        tiles.show(style, custom: custom, collection: collection)
        let reason = style == LiquidGlass.style ? liquidReason.map { L.t($0.textID) } : nil
        let appeared = reason != nil && (reasonLine.isHidden || reasonLine.stringValue != reason)
        reasonLine.stringValue = reason ?? ""
        reasonLine.isHidden = reason == nil
        if appeared {
            NSAccessibility.post(element: reasonLine, notification: .announcementRequested,
                                 userInfo: [.announcement: reasonLine.stringValue, .priority: NSAccessibilityPriorityLevel.high.rawValue])
        }
    }

    /// The last import's or export's error, until the next choice, import or export; nil takes it away.
    var error: ThemeError? {
        didSet {
            problem.stringValue = error.map(Self.text) ?? ""
            problemRow.isHidden = error == nil
            guard error != nil else { return }
            NSAccessibility.post(element: problem, notification: .announcementRequested,
                                 userInfo: [.announcement: problem.stringValue, .priority: NSAccessibilityPriorityLevel.high.rawValue])
        }
    }

    private static func text(_ error: ThemeError) -> String {
        switch error {
        case .read: return L.t("settings.appearance.style.error.read")
        case .tooLarge: return L.t("settings.appearance.style.error.too-large")
        case .notATheme: return L.t("settings.appearance.style.error.not-a-theme")
        case .newerVersion: return L.t("settings.appearance.style.error.newer-version")
        case .fields: return L.t("settings.appearance.style.error.fields")
        case .name: return L.t("settings.appearance.style.error.name")
        case .opacity: return L.t("settings.appearance.style.error.opacity")
        case .color(let key): return L.t("settings.appearance.style.error.color", key)
        case .material: return L.t("settings.appearance.style.error.material")
        case .sheen: return L.t("settings.appearance.style.error.sheen")
        case .collection: return L.t("settings.appearance.style.error.collection")
        case .save: return L.t("settings.appearance.style.error.save")
        case .export: return L.t("settings.appearance.style.error.export")
        }
    }
}

/// The tiles in lines of `columns`: one radio group and one tab stop. The arrow keys move the focus only.
final class StyleTiles: NSView {
    /// Between two previews.
    static let gap: CGFloat = 8
    /// The built-in styles' names; Custom has the file's own.
    private static let names: [(style: String, name: String)] = [
        (NotchTheme.defaultStyle, L.id("settings.appearance.style.default")), ("midnight", L.id("settings.appearance.style.midnight")),
        ("lagoon", L.id("settings.appearance.style.lagoon")), ("ember", L.id("settings.appearance.style.ember")),
        ("orchid", L.id("settings.appearance.style.orchid")), ("graphite", L.id("settings.appearance.style.graphite")),
        ("frost", L.id("settings.appearance.style.frost"))
    ]
    private static let liquidName = L.id("settings.appearance.style.liquid-glass")

    var choose: ((String) -> Void)?
    var columns = 5
    private(set) var tiles: [StyleTile] = []
    /// Default and the built-in styles, which never change; the collection's and Custom follow them.
    private var fixed = 0

    init() {
        super.init(frame: .zero)
        for (style, name) in Self.names where style == NotchTheme.defaultStyle || NotchTheme.builtIn[style] != nil {
            add(style).set(NotchTheme.builtIn[style], name: L.t(name))
        }
        // Liquid Glass after Frost, where the system has the material.
        if LiquidBackdrop.isAvailable { add(LiquidGlass.style).set(nil, name: L.t(Self.liquidName)) }
        fixed = tiles.count
        setAccessibilityElement(true)
        setAccessibilityRole(.radioGroup)
        setAccessibilityLabel(L.t("settings.appearance.style"))
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    private func add(_ style: String) -> StyleTile {
        let tile = StyleTile(style: style) { [weak self] in self?.choose?(style) }
        tile.move = { [weak self, weak tile] columns, rows in if let self, let tile { self.moveFocus(from: tile, columns: columns, rows: rows) } }
        tile.isTabStop = { [weak self, weak tile] in self?.tabStop === tile }
        tiles.append(tile)
        addSubview(tile)
        return tile
    }

    func show(_ style: String, custom: NotchTheme?, collection: [NotchTheme] = []) {
        // The collection's themes in file order, then Custom. An imported name can be a built-in style's, so its tile says "custom".
        let wanted = zip(NotchTheme.collectionStyles, collection).map { ($0, $1) } + (custom.map { [(NotchTheme.customStyle, $0)] } ?? [])
        var previous = Array(tiles[fixed...])
        tiles.removeSubrange(fixed...)
        for (id, theme) in wanted {
            let tile: StyleTile
            if let index = previous.firstIndex(where: { $0.style == id }) {
                // Kept, so a focused tile keeps the focus.
                tile = previous.remove(at: index)
                tiles.append(tile)
            } else {
                tile = add(id)
            }
            tile.set(theme, name: theme.name, accessibility: L.t("settings.appearance.style.custom", theme.name))
        }
        previous.forEach { $0.removeFromSuperview() }
        // Assistive tech and the outline read the tiles in the order of the views.
        if subviews != tiles { subviews = tiles }
        for tile in tiles { tile.isChosen = tile.style == style }
        invalidateIntrinsicContentSize()
        needsLayout = true
    }

    /// The focused tile, else the selected one.
    private var tabStop: StyleTile? { tiles.first { window?.firstResponder === $0 } ?? tiles.first(where: \.isChosen) ?? tiles.first }

    private func moveFocus(from tile: StyleTile, columns horizontal: Int, rows: Int) {
        guard let index = tiles.firstIndex(where: { $0 === tile }) else { return }
        let next = index + horizontal + rows * columns
        if tiles.indices.contains(next) { window?.makeFirstResponder(tiles[next]) }
    }

    // MARK: Layout. A tile is wider than its preview by the ring around it.

    override var isFlipped: Bool { true }
    override var intrinsicContentSize: NSSize {
        let lines = CGFloat((tiles.count + columns - 1) / columns)
        return NSSize(width: NSView.noIntrinsicMetric, height: lines * StyleTile.size.height + max(0, lines - 1) * 6)
    }
    override func layout() {
        super.layout()
        for (index, tile) in tiles.enumerated() {
            tile.frame = NSRect(x: CGFloat(index % columns) * (StyleTile.preview.width + Self.gap) - StyleTile.ring,
                                y: CGFloat(index / columns) * (StyleTile.size.height + 6), width: StyleTile.size.width, height: StyleTile.size.height)
        }
    }
}

/// A glass tile's light at the preview's size (spec/themes.md, Tiles): the reflection and the lower bevel inside the
/// preview's shape, the catchlights on its rim. No blur, glow or pointer light. The tile is flipped, so y runs down as in the
/// spec's points.
enum GlassPreview {
    private static func gradient(_ color: NotchTheme.Color, alphas: [Double], at locations: [Double]) -> CGGradient? {
        let colors = alphas.map { Palette.color(color, alpha: CGFloat($0)).cgColor }
        return CGGradient(colorsSpace: CGColorSpace(name: CGColorSpace.sRGB), colors: colors as CFArray, locations: locations.map { CGFloat($0) })
    }

    static func reflection(_ glass: NotchTheme.Glass, in rect: NSRect, clip: NSBezierPath) {
        guard let context = NSGraphicsContext.current?.cgContext else { return }
        context.saveGState()
        defer { context.restoreGState() }
        clip.addClip()
        let w = rect.width, h = rect.height, stops = GlassReflection.locations(from: 0, to: 1)
        for light in [NotchTheme.Glass.Light.wash, .highlight] {
            guard let shape = NotchTheme.Glass.ellipse(light),
                  let gradient = gradient(glass.color(light), alphas: stops.map { glass.alpha(light) * NotchTheme.Glass.falloff($0) }, at: stops) else { continue }
            context.saveGState()
            context.translateBy(x: rect.minX + CGFloat(shape.x) * w, y: rect.minY + CGFloat(shape.y) * h)
            context.scaleBy(x: CGFloat(shape.rx) * w, y: CGFloat(shape.ry) * h)
            context.drawRadialGradient(gradient, startCenter: .zero, startRadius: 0, endCenter: .zero, endRadius: 1, options: [])
            context.restoreGState()
        }
        let normal = NotchTheme.Glass.satinNormal, half = CGFloat(NotchTheme.Glass.satinWidth / 2) * w
        let center = CGPoint(x: rect.minX + CGFloat(NotchTheme.Glass.satinCenter.x) * w, y: rect.minY + CGFloat(NotchTheme.Glass.satinCenter.y) * h)
        let offset = CGPoint(x: CGFloat(normal.x) * half, y: CGFloat(normal.y) * half)
        if let satin = gradient(glass.color(.satin), alphas: stops.map { glass.alpha(.satin) * NotchTheme.Glass.falloff(abs(2 * $0 - 1)) }, at: stops) {
            context.drawLinearGradient(satin, start: CGPoint(x: center.x - offset.x, y: center.y - offset.y),
                                       end: CGPoint(x: center.x + offset.x, y: center.y + offset.y), options: [])
        }
        // The lower bevel: from the bottom edge up 3; the corners' clip fades it out where the outline rises.
        if let bevel = gradient(glass.bevelColor, alphas: [glass.bevelAlpha, 0], at: [0, 1]) {
            context.drawLinearGradient(bevel, start: CGPoint(x: rect.midX, y: rect.maxY),
                                       end: CGPoint(x: rect.midX, y: rect.maxY - CGFloat(NotchTheme.Glass.bevelWidth)), options: [])
        }
    }

    /// On the 1-wide `ring` of a rounded rectangle with corner `radius`: where it is nearest the top-left and bottom-right corners.
    static func catchlights(_ glass: NotchTheme.Glass, in rect: NSRect, radius: CGFloat, ring: NSBezierPath) {
        guard let context = NSGraphicsContext.current?.cgContext else { return }
        context.saveGState()
        defer { context.restoreGState() }
        ring.addClip()
        // The middle of the corner's arc, half a point inside the edge.
        let inset = (radius - 0.5) * (1 - 1 / CGFloat(2).squareRoot()) + 0.5
        let reach = CGFloat(NotchTheme.Glass.catchlightRadius(height: Double(rect.height)))
        let stops = GlassReflection.locations(from: 0, to: 1)
        for (kind, center) in [(NotchTheme.Glass.Catchlight.upper, CGPoint(x: rect.minX + inset, y: rect.minY + inset)),
                               (.lower, CGPoint(x: rect.maxX - inset, y: rect.maxY - inset))] {
            guard let light = gradient(glass.color(kind), alphas: stops.map { glass.peak(kind) * (1 - $0) * (1 - $0) }, at: stops) else { continue }
            context.drawRadialGradient(light, startCenter: center, startRadius: 0, endCenter: center, endRadius: reach, options: [])
        }
    }
}

/// Liquid Glass's tile (spec/themes.md, Liquid Glass (macOS)): light glass over a drawn blue and violet background with a coral
/// disc, as on Windows. It shows nothing of the screen. The tile is flipped, so y runs down.
enum LiquidPreview {
    static func draw(in rect: NSRect) {
        func rounded(_ rect: NSRect, _ radius: CGFloat) -> NSBezierPath { NSBezierPath(roundedRect: rect, xRadius: radius, yRadius: radius) }
        let shape = rounded(rect, 8)
        NSGraphicsContext.saveGraphicsState()
        shape.addClip()
        NSGradient(colors: [Palette.rgb(0x3D6BFF), Palette.rgb(0x8A4DFF)], atLocations: [0, 1], colorSpace: .sRGB)?.draw(in: rect, angle: 35)
        Palette.rgb(0xFF7A66).setFill()
        NSBezierPath(ovalIn: NSRect(x: rect.maxX - 30, y: rect.minY + 6, width: 24, height: 24)).fill()
        // The glass: one light piece with a bright, thin edge, set into the background like the notch into the menu bar.
        let glass = NSRect(x: rect.minX + 6, y: rect.minY + 12, width: rect.width - 12, height: rect.height - 18)
        Palette.rgb(0xFFFFFF, alpha: 0.42).setFill()
        rounded(glass, 9).fill()
        let edge = rounded(glass.insetBy(dx: 0.5, dy: 0.5), 8.5)
        edge.lineWidth = 1
        Palette.rgb(0xFFFFFF, alpha: 0.85).setStroke()
        edge.stroke()
        Palette.rgb(0x1E1F23, alpha: 0.85).setFill()
        rounded(NSRect(x: glass.minX + 8, y: glass.minY + 8, width: 26, height: 4), 2).fill()
        Palette.rgb(0xFFFFFF, alpha: 0.30).setFill()
        let card = NSRect(x: glass.minX + 6, y: glass.minY + 17, width: glass.width - 12, height: glass.height - 23)
        rounded(card, 5).fill()
        Palette.rgb(0x1B1C1F).setFill()
        rounded(NSRect(x: card.minX + 6, y: card.midY - 2, width: 22, height: 4), 2).fill()
        NSGraphicsContext.restoreGraphicsState()
    }
}

/// One style: a small picture drawn from its own values, with the name under it. Native as a button; Space and Return choose it.
final class StyleTile: NSButton, OutlineRoleProviding {
    /// A picture theme's tile picture, small and kept per theme; the theme's own pictures are not decoded for it.
    private static var tilePictures: [ObjectIdentifier: NSImage] = [:]
    static func tilePicture(_ pictures: PictureTheme) -> NSImage? {
        if let known = tilePictures[ObjectIdentifier(pictures)] { return known }
        guard let image = pictures.tilePicture()?.small(width: 60) else { return nil }
        let picture = NSImage(cgImage: image, size: NSSize(width: CGFloat(image.width) / 2, height: CGFloat(image.height) / 2))
        tilePictures[ObjectIdentifier(pictures)] = picture
        return picture
    }

    static let preview = NSSize(width: 72, height: 44)
    /// The selection ring's reach: 2 wide, 2 outside the preview.
    static let ring: CGFloat = 4
    static let size = NSSize(width: preview.width + ring * 2, height: preview.height + ring * 2 + 17)

    let style: String
    private let handler: () -> Void
    private(set) var theme: NotchTheme?
    private(set) var name = ""
    var isChosen = false {
        didSet {
            guard oldValue != isChosen else { return }
            refreshToolTip()
            needsDisplay = true
            NSAccessibility.post(element: self, notification: .valueChanged)
        }
    }
    var move: ((_ columns: Int, _ rows: Int) -> Void)?
    var isTabStop: (() -> Bool)?

    init(style: String, handler: @escaping () -> Void) {
        self.style = style
        self.handler = handler
        super.init(frame: NSRect(origin: .zero, size: Self.size))
        title = ""
        isBordered = false
        setButtonType(.momentaryChange)
        focusRingType = .exterior
        target = self
        action = #selector(invoke)
        identifier = NSUserInterfaceItemIdentifier("style-" + style)
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
    @objc private func invoke() { handler() }

    /// `theme`: nil for Default.
    func set(_ theme: NotchTheme?, name: String, accessibility: String? = nil) {
        self.theme = theme
        self.name = name
        setAccessibilityLabel(accessibility ?? name)
        refreshToolTip()
        needsDisplay = true
    }

    // MARK: Accessibility

    var outlineRole: Outline.Role? { .toggle }
    var outlineChecked: Bool? { isChosen }
    override func accessibilityRole() -> NSAccessibility.Role? { .radioButton }
    override func accessibilityValue() -> Any? { NSNumber(value: isChosen ? 1 : 0) }
    /// NSButton's own press runs the action but can report failure.
    override func accessibilityPerformPress() -> Bool {
        guard isEnabled else { return false }
        performClick(nil)
        return true
    }

    // MARK: Keyboard

    /// A click leaves the focus where it was, as other buttons do.
    override var acceptsFirstResponder: Bool { NSApp.currentEvent?.type != .leftMouseDown }
    override var canBecomeKeyView: Bool { !isHiddenOrHasHiddenAncestor && isTabStop?() != false }
    override func keyDown(with event: NSEvent) {
        switch event.specialKey {
        case .leftArrow?: move?(-1, 0)
        case .rightArrow?: move?(1, 0)
        case .upArrow?: move?(0, -1)
        case .downArrow?: move?(0, 1)
        case .carriageReturn?, .enter?: if !event.isARepeat { performClick(nil) }
        default:
            if event.charactersIgnoringModifiers == " " { if !event.isARepeat { performClick(nil) } } else { super.keyDown(with: event) }
        }
    }
    override var focusRingMaskBounds: NSRect { previewRect.insetBy(dx: -Self.ring, dy: -Self.ring) }
    override func drawFocusRingMask() {
        NSBezierPath(roundedRect: focusRingMaskBounds, xRadius: 8 + Self.ring, yRadius: 8 + Self.ring).fill()
    }

    // MARK: Drawing

    override var isFlipped: Bool { true }
    override var intrinsicContentSize: NSSize { Self.size }
    private var previewRect: NSRect { NSRect(origin: NSPoint(x: Self.ring, y: Self.ring), size: Self.preview) }

    private var nameText: NSAttributedString {
        let paragraph = NSMutableParagraphStyle()
        paragraph.alignment = .center
        paragraph.lineBreakMode = .byTruncatingTail
        return NSAttributedString(string: name, attributes: [.font: NSFont.systemFont(ofSize: 11, weight: isChosen ? .semibold : .regular),
                                                             .foregroundColor: NSColor.labelColor, .paragraphStyle: paragraph])
    }
    private func refreshToolTip() { toolTip = ceil(nameText.size().width) > Self.size.width ? name : nil }

    override func draw(_ dirtyRect: NSRect) {
        let rect = previewRect
        func rounded(_ rect: NSRect, _ radius: CGFloat) -> NSBezierPath { NSBezierPath(roundedRect: rect, xRadius: radius, yRadius: radius) }
        /// A 1-wide line just inside `rect`, from `top` at its top to `bottom` at its bottom.
        func outline(_ rect: NSRect, _ radius: CGFloat, _ top: NSColor, _ bottom: NSColor) {
            let ring = rounded(rect, radius)
            ring.append(rounded(rect.insetBy(dx: 1, dy: 1), radius - 1))
            ring.windingRule = .evenOdd
            // Flipped, so 90 degrees runs from the top down.
            NSGradient(colors: [top, bottom], atLocations: [0, 1], colorSpace: .sRGB)?.draw(in: ring, angle: 90)
        }
        if style == LiquidGlass.style {
            LiquidPreview.draw(in: rect)
        } else { Palette.plain {
            let top: NSColor, bottom: NSColor, card: NSColor, border: (NSColor, NSColor), cardBorder: (NSColor, NSColor), accent: NSColor
            if let theme {
                let alpha = CGFloat(theme.opacity) / 100
                (top, bottom) = (Palette.color(theme.top, alpha: alpha), Palette.color(theme.bottom, alpha: alpha))
                (card, accent) = (Palette.color(theme.card), Palette.color(theme.glassAccent ?? theme.accent))
                // Glass: the rim as the outline and an inset card, with no blur, glow or pointer light.
                if let glass = theme.glass, let inset = theme.insetOutline {
                    let rim = CGFloat(glass.rimAlpha)
                    border = (Palette.color(glass.rimStart, alpha: rim), Palette.color(glass.rimEnd, alpha: rim))
                    cardBorder = (Palette.color(inset.top), Palette.color(inset.bottom))
                } else {
                    border = (Palette.color(theme.border), Palette.color(theme.border))
                    cardBorder = border
                }
            } else {
                (top, bottom) = (Palette.surface, Palette.surface)
                (card, accent) = (Palette.card, Palette.accent)
                (border, cardBorder) = ((Palette.outline, Palette.outline), (Palette.stroke, Palette.stroke))
            }
            // Flipped, so 90 degrees runs from the top down.
            NSGradient(colors: [top, bottom], atLocations: [0, 1], colorSpace: .sRGB)?.draw(in: rounded(rect, 8), angle: 90)
            let glass = theme?.glass
            if let glass { GlassPreview.reflection(glass, in: rect, clip: rounded(rect, 8)) }
            outline(rect, 8, border.0, border.1)
            if let glass {
                let ring = rounded(rect, 8)
                ring.append(rounded(rect.insetBy(dx: 1, dy: 1), 7))
                ring.windingRule = .evenOdd
                GlassPreview.catchlights(glass, in: rect, radius: 8, ring: ring)
            }
            Palette.textPrimary.withAlphaComponent(0.7).setFill()
            rounded(NSRect(x: rect.minX + 8, y: rect.minY + 8, width: 26, height: 4), 2).fill()
            let inner = NSRect(x: rect.minX + 8, y: rect.minY + 18, width: rect.width - 16, height: rect.height - 26)
            card.setFill()
            rounded(inner, 5).fill()
            outline(inner, 5, cardBorder.0, cardBorder.1)
            accent.setFill()
            rounded(NSRect(x: inner.minX + 6, y: inner.midY - 2, width: 22, height: 4), 2).fill()
            // A picture theme: the first part's rest picture stands on the card's top edge, at the trailing side, within
            // 30 x 16, its lower end 2 below the edge (spec/picture-themes.md, Everywhere else).
            if let pictures = theme?.pictures, let picture = StyleTile.tilePicture(pictures) {
                let size = picture.size, fit = min(30 / size.width, 16 / size.height, 1)
                let (w, h) = (size.width * fit, size.height * fit)
                picture.draw(in: NSRect(x: inner.maxX - 6 - w, y: inner.minY + 2 - h, width: w, height: h), from: .zero, operation: .sourceOver,
                             fraction: 1, respectFlipped: true, hints: [.interpolation: NSImageInterpolation.high.rawValue])
            }
        } }
        if isHighlighted {
            NSColor.black.withAlphaComponent(0.2).setFill()
            rounded(rect, 8).fill()
        }
        if isChosen {
            NSColor.labelColor.setStroke()
            let ring = rounded(rect.insetBy(dx: -3, dy: -3), 11)
            ring.lineWidth = 2
            ring.stroke()
            // Every style is dark, so the badge is light.
            let badge = NSRect(x: rect.maxX - 17, y: rect.maxY - 17, width: 14, height: 14)
            Palette.textPrimary.setFill()
            NSBezierPath(ovalIn: badge).fill()
            let check = NSBezierPath()
            check.move(to: NSPoint(x: badge.minX + 4, y: badge.minY + 7.2))
            check.line(to: NSPoint(x: badge.minX + 6.2, y: badge.minY + 9.4))
            check.line(to: NSPoint(x: badge.minX + 10.2, y: badge.minY + 4.8))
            check.lineWidth = 1.6
            check.lineCapStyle = .round
            check.lineJoinStyle = .round
            Palette.onAccent.setStroke()
            check.stroke()
        }
        nameText.draw(with: NSRect(x: 0, y: rect.maxY + Self.ring + 2, width: bounds.width, height: 15), options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine])
    }
}
