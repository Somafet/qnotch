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
        super.init(frame: .zero)
        tiles.choose = choose
        let header = row([label(L.t("settings.appearance.style"), size: 13), spacer(), exportButton, importButton], spacing: 8)
        let stack = column([header, tiles, problemRow], spacing: 8)
        stack.detachesHiddenViews = true
        embed(stack, in: self, inset: NSEdgeInsets(top: 10, left: 14, bottom: 10, right: 14), fill: true)
        tiles.columns = max(1, Int((width - 28 + StyleTiles.gap) / (StyleTile.preview.width + StyleTiles.gap)))
        for view in [header, tiles] { view.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true }
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    /// `custom`: the imported style, nil without one.
    func show(_ style: String, custom: NotchTheme?) {
        exportButton.isHidden = style == NotchTheme.defaultStyle
        tiles.show(style, custom: custom)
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
        ("orchid", L.id("settings.appearance.style.orchid")), ("graphite", L.id("settings.appearance.style.graphite"))
    ]

    var choose: ((String) -> Void)?
    var columns = 5
    private(set) var tiles: [StyleTile] = []

    init() {
        super.init(frame: .zero)
        for (style, name) in Self.names where style == NotchTheme.defaultStyle || NotchTheme.builtIn[style] != nil {
            add(style).set(NotchTheme.builtIn[style], name: L.t(name))
        }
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

    func show(_ style: String, custom: NotchTheme?) {
        let last = tiles.last.flatMap { $0.style == NotchTheme.customStyle ? $0 : nil }
        if let custom {
            (last ?? add(NotchTheme.customStyle)).set(custom, name: custom.name, accessibility: L.t("settings.appearance.style.custom", custom.name))
        } else if let last {
            last.removeFromSuperview()
            tiles.removeLast()
        }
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

/// One style: a small picture drawn from its own values, with the name under it. Native as a button; Space and Return choose it.
final class StyleTile: NSButton, OutlineRoleProviding {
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
        /// A 1-wide line just inside `rect`.
        func outline(_ rect: NSRect, _ radius: CGFloat, _ color: NSColor) {
            color.setStroke()
            rounded(rect.insetBy(dx: 0.5, dy: 0.5), radius - 0.5).stroke()
        }
        Palette.plain {
            let top: NSColor, bottom: NSColor, card: NSColor, border: NSColor, cardBorder: NSColor, accent: NSColor
            if let theme {
                let alpha = CGFloat(theme.opacity) / 100
                (top, bottom) = (Palette.color(theme.top, alpha: alpha), Palette.color(theme.bottom, alpha: alpha))
                (card, border, accent) = (Palette.color(theme.card), Palette.color(theme.border), Palette.color(theme.accent))
                cardBorder = border
            } else {
                (top, bottom) = (Palette.surface, Palette.surface)
                (card, border, accent) = (Palette.card, Palette.outline, Palette.accent)
                cardBorder = Palette.stroke
            }
            // Flipped, so 90 degrees runs from the top down.
            NSGradient(colors: [top, bottom], atLocations: [0, 1], colorSpace: .sRGB)?.draw(in: rounded(rect, 8), angle: 90)
            outline(rect, 8, border)
            Palette.textPrimary.withAlphaComponent(0.7).setFill()
            rounded(NSRect(x: rect.minX + 8, y: rect.minY + 8, width: 26, height: 4), 2).fill()
            let inner = NSRect(x: rect.minX + 8, y: rect.minY + 18, width: rect.width - 16, height: rect.height - 26)
            card.setFill()
            rounded(inner, 5).fill()
            outline(inner, 5, cardBorder)
            accent.setFill()
            rounded(NSRect(x: inner.minX + 6, y: inner.midY - 2, width: 22, height: 4), 2).fill()
        }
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
