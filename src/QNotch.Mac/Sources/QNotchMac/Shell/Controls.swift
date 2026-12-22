import AppKit
import QNotchMacCore

// MARK: - Layout helpers

func label(_ text: String, size: CGFloat = 13, weight: NSFont.Weight = .regular, color: NSColor = .labelColor) -> NSTextField {
    let view = NSTextField(wrappingLabelWithString: text)
    view.font = Palette.font(ofSize: size, weight: weight)
    view.textColor = Palette.foreground(color)
    view.isSelectable = false
    return view
}

/// A single-line label that truncates instead of wrapping.
func line(_ text: String, size: CGFloat = 13, weight: NSFont.Weight = .regular, color: NSColor = .labelColor) -> NSTextField {
    let view = NSTextField(labelWithString: text)
    view.font = Palette.font(ofSize: size, weight: weight)
    view.textColor = Palette.foreground(color)
    view.lineBreakMode = .byTruncatingTail
    view.cell?.truncatesLastVisibleLine = true
    return view
}

/// A single-line label for a value that changes while everything else is idle (the stats wings).
/// It draws like `line`, but a new value of the same width only redraws: setting an NSTextField's
/// value runs a constraint and layout pass over the whole window each time.
final class LiveText: NSView {
    private let cell = NSTextFieldCell(textCell: "")
    private var size = NSSize.zero
    /// With monospaced digits, a value's width depends only on where its digits are.
    private let uniformDigits: Bool
    private var shape = ""

    init(size points: CGFloat, weight: NSFont.Weight, color: NSColor, font: NSFont? = nil, uniformDigits: Bool = false) {
        self.uniformDigits = uniformDigits
        super.init(frame: .zero)
        cell.font = font ?? Palette.font(ofSize: points, weight: weight)
        cell.textColor = Palette.foreground(color)
        cell.isBezeled = false
        cell.isBordered = false
        cell.drawsBackground = false
        cell.isEditable = false
        cell.isSelectable = false
        cell.lineBreakMode = .byTruncatingTail
        cell.truncatesLastVisibleLine = true
        size = measured()
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    var stringValue: String {
        get { cell.stringValue }
        set {
            guard newValue != cell.stringValue else { return }
            cell.stringValue = newValue
            let nextShape = uniformDigits ? String(newValue.map { $0.isASCII && $0.isNumber ? "0" : $0 }) : newValue
            defer { needsDisplay = true }
            guard nextShape != shape else { return }
            shape = nextShape
            let next = measured()
            if next != size {
                size = next
                invalidateIntrinsicContentSize()
            }
        }
    }

    private func measured() -> NSSize {
        let fit = cell.cellSize
        return NSSize(width: ceil(fit.width), height: ceil(fit.height))
    }

    override var intrinsicContentSize: NSSize { size }
    override func draw(_ dirtyRect: NSRect) { cell.draw(withFrame: bounds, in: self) }
    override func viewDidChangeEffectiveAppearance() {
        super.viewDidChangeEffectiveAppearance()
        needsDisplay = true
    }
}

func column(_ views: [NSView], spacing: CGFloat = 12, alignment: NSLayoutConstraint.Attribute = .leading) -> NSStackView {
    let stack = NSStackView(views: views)
    stack.orientation = .vertical
    stack.alignment = alignment
    stack.spacing = spacing
    return stack
}

func row(_ views: [NSView], spacing: CGFloat = 8) -> NSStackView {
    let stack = NSStackView(views: views)
    stack.orientation = .horizontal
    stack.alignment = .centerY
    stack.spacing = spacing
    return stack
}

func spacer() -> NSView {
    let view = NSView()
    view.setContentHuggingPriority(.init(1), for: .horizontal)
    view.setContentHuggingPriority(.init(1), for: .vertical)
    return view
}

func embed(_ child: NSView, in parent: NSView, inset: NSEdgeInsets = NSEdgeInsets(top: 16, left: 16, bottom: 16, right: 16), fill: Bool = false) {
    child.translatesAutoresizingMaskIntoConstraints = false
    parent.addSubview(child)
    NSLayoutConstraint.activate([
        child.leadingAnchor.constraint(equalTo: parent.leadingAnchor, constant: inset.left),
        child.trailingAnchor.constraint(equalTo: parent.trailingAnchor, constant: -inset.right),
        child.topAnchor.constraint(equalTo: parent.topAnchor, constant: inset.top),
        fill ? child.bottomAnchor.constraint(equalTo: parent.bottomAnchor, constant: -inset.bottom)
             : child.bottomAnchor.constraint(lessThanOrEqualTo: parent.bottomAnchor, constant: -inset.bottom)
    ])
}

func embed(_ child: NSView, in parent: NSView, inset: CGFloat, fill: Bool = false) {
    embed(child, in: parent, inset: NSEdgeInsets(top: inset, left: inset, bottom: inset, right: inset), fill: fill)
}

func size(_ view: NSView, width: CGFloat? = nil, height: CGFloat? = nil) {
    view.translatesAutoresizingMaskIntoConstraints = false
    if let width { view.widthAnchor.constraint(equalToConstant: width).isActive = true }
    if let height { view.heightAnchor.constraint(equalToConstant: height).isActive = true }
}

func symbol(_ name: String, size: CGFloat, weight: NSFont.Weight = .regular, color: NSColor) -> NSImageView {
    let image = NSImage(systemSymbolName: name, accessibilityDescription: nil)?
        .withSymbolConfiguration(.init(pointSize: size, weight: weight)) ?? NSImage()
    let view = NSImageView(image: image)
    view.contentTintColor = Palette.foreground(color)
    view.setAccessibilityElement(false)
    return view
}

// MARK: - Surfaces

/// A layer-backed rounded fill. Colors resolve against the view's own appearance, so the same
/// view works in the dark notch and in the system-appearance Settings window.
class FillView: NSView {
    var fill: NSColor? { didSet { needsDisplay = true; updateInset(insetColors) } }
    var stroke: NSColor? { didSet { needsDisplay = true; updateInset(insetColors) } }
    var radius: CGFloat { didSet { needsDisplay = true } }
    /// A picture theme's frame in place of the fill and outline (spec/picture-themes.md, Frames); nil keeps the colors.
    var frameSlot: String? { didSet { needsDisplay = true } }
    /// Under the pointer or pressed, for a frame.
    var frameTint: FrameArt.Tint? { didSet { needsDisplay = true } }
    private let frameArt = FrameLayerCache()
    /// Whether a frame is drawn now.
    private(set) var isFramed = false

    init(fill: NSColor? = nil, stroke: NSColor? = nil, radius: CGFloat = 0) {
        self.fill = fill
        self.stroke = stroke
        self.radius = radius
        super.init(frame: .zero)
        wantsLayer = true
        layer?.cornerCurve = .continuous
        // Built with the style on screen, like the colors, so it is there before the first display.
        updateInset(insetColors)
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    override var wantsUpdateLayer: Bool { true }
    override func setFrameSize(_ newSize: NSSize) {
        super.setFrameSize(newSize)
        if frameSlot != nil { needsDisplay = true }
    }
    override func updateLayer() {
        guard let layer else { return }
        if let frameSlot, !Palette.isPlain, bounds.width > 0, bounds.height > 0,
           frameArt.apply(frameSlot, to: layer, size: bounds.size, scale: window?.backingScaleFactor ?? 2, tint: frameTint) {
            // The picture is the fill, the outline and the shape.
            isFramed = true
            layer.cornerRadius = 0
            layer.backgroundColor = nil
            layer.borderWidth = 0
            updateInset(nil)
            return
        }
        if isFramed { frameArt.clear(layer); isFramed = false }
        let inset = insetColors
        effectiveAppearance.performAsCurrentDrawingAppearance {
            layer.backgroundColor = fill?.cgColor
            layer.borderColor = inset == nil ? stroke?.cgColor : nil
        }
        layer.borderWidth = stroke == nil || inset != nil ? 0 : 1
        layer.cornerRadius = radius
        updateInset(inset)
    }

    // MARK: Glass inset (spec/themes.md, Glass)

    /// The gradient outline of an inset card; nil unless a glass style is on and this is a card or raised surface with the
    /// card outline. A strong outline (edit mode, pop-ups) stays as it is, because it means something.
    private(set) var insetOutline: CAGradientLayer?

    /// Was drawn in the card or raised fill: a hover fill keeps the inset outline.
    private var isCard = false
    private var insetColors: (top: NSColor, bottom: NSColor)? {
        if let fill, fill == Palette.card || fill == Palette.raised { isCard = true }
        guard isCard, let inset = Palette.inset, let stroke, stroke == Palette.stroke else { return nil }
        return inset
    }

    private func updateInset(_ colors: (top: NSColor, bottom: NSColor)?) {
        guard let layer else { return }
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        defer { CATransaction.commit() }
        guard let colors else {
            insetOutline?.removeFromSuperlayer()
            insetOutline = nil
            return
        }
        let gradient = insetOutline ?? CAGradientLayer()
        if insetOutline == nil {
            insetOutline = gradient
            // The outline's own shape: a border on the mask has the card's corners exactly.
            let mask = CALayer()
            mask.borderWidth = 1
            mask.borderColor = NSColor.black.cgColor
            gradient.mask = mask
            for part in [gradient, mask] { part.autoresizingMask = [.layerWidthSizable, .layerHeightSizable] }
            layer.insertSublayer(gradient, at: 0)
        }
        layer.borderWidth = 0
        gradient.colors = [colors.top.cgColor, colors.bottom.cgColor]
        // From the top down, in this view's own direction.
        gradient.startPoint = CGPoint(x: 0.5, y: isFlipped ? 0 : 1)
        gradient.endPoint = CGPoint(x: 0.5, y: isFlipped ? 1 : 0)
        layoutInset()
    }

    private func layoutInset() {
        guard let gradient = insetOutline, let layer, let mask = gradient.mask else { return }
        gradient.frame = layer.bounds
        gradient.contentsScale = layer.contentsScale
        mask.frame = gradient.bounds
        mask.cornerRadius = radius
        mask.cornerCurve = layer.cornerCurve
    }

    override func layout() {
        super.layout()
        guard insetOutline != nil else { return }
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        layoutInset()
        CATransaction.commit()
    }

    /// Changes the fill with a short cross-fade (hover and selection feedback).
    func setFill(_ color: NSColor?, animated: Bool) {
        fill = color
        guard let layer, !isFramed else { return }
        var value: CGColor?
        effectiveAppearance.performAsCurrentDrawingAppearance { value = color?.cgColor }
        if animated { Motion.animate(0.14) { layer.backgroundColor = value } } else { layer.backgroundColor = value }
    }
}

/// Windows-style card: raised fill, hairline stroke, the panel's concentric card corners, optional title.
final class CardView: FillView {
    /// Its title, where a picture theme's part must not stand (spec/picture-themes.md, In the panel).
    private(set) weak var title: NSTextField?
    /// What the card holds below its title, where a part may stand only where nothing shows (spec/picture-themes.md, Inside a card).
    private(set) weak var content: NSView?

    init(title: String?, content: NSView, padding: CGFloat = 14) {
        super.init(fill: FillView.cardFill, stroke: Palette.stroke, radius: PanelMetrics.cardRadius)
        frameSlot = "card"
        self.content = content
        let (left, right) = FillView.cardSides(padding)
        layer?.cornerCurve = PanelMetrics.cardCorner
        content.translatesAutoresizingMaskIntoConstraints = false
        addSubview(content)
        var top = topAnchor
        var topInset = padding
        if let title {
            let text = line(title, size: 12, weight: .semibold, color: Palette.textSecondary)
            text.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
            let header = text
            self.title = text
            header.translatesAutoresizingMaskIntoConstraints = false
            addSubview(header)
            NSLayoutConstraint.activate([
                header.leadingAnchor.constraint(equalTo: leadingAnchor, constant: left),
                header.trailingAnchor.constraint(equalTo: trailingAnchor, constant: -right),
                header.topAnchor.constraint(equalTo: topAnchor, constant: padding)
            ])
            top = header.bottomAnchor
            topInset = 8
        }
        NSLayoutConstraint.activate([
            content.leadingAnchor.constraint(equalTo: leadingAnchor, constant: left),
            content.trailingAnchor.constraint(equalTo: trailingAnchor, constant: -right),
            content.topAnchor.constraint(equalTo: top, constant: topInset),
            content.bottomAnchor.constraint(equalTo: bottomAnchor, constant: -padding)
        ])
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
}

// MARK: - Buttons

/// A borderless button with hover and press feedback. Keyboard focus, accessibility and actions
/// stay native (NSButton); only the look is custom. The fill is the button's own layer background.
final class HoverButton: NSButton, OutlineRoleProviding, StyledFocus {
    /// `link`: a small accent-colored text action for a page's caption strip (10 pt, no fill until hovered).
    enum Style { case icon, plain, accent, accentCircle, chip, tab, row, link }

    let style: Style
    var handler: () -> Void
    var isSelectedLook = false { didSet { if oldValue != isSelectedLook { refresh(animated: true) } } }
    /// A radio-style choice (a preset chip): reads as a radio button, checked while `isSelectedLook`,
    /// rather than a selected button.
    var isChoice = false
    var tint: NSColor? { didSet { refresh(animated: false) } }
    var text: String { didSet { refresh(animated: false); invalidateIntrinsicContentSize() } }
    var padding = NSSize(width: 12, height: 6) { didSet { invalidateIntrinsicContentSize() } }
    /// Scale while pressed: 0.97 (spec/ui-conventions.md, Motion), except rows and text links; 1 keeps the button still.
    lazy var pressScale: CGFloat = style == .row || style == .link ? 1 : 0.97
    private var hovering = false
    private var pressing = false
    private var tracking: NSTrackingArea?
    private var fixedSize: NSSize?
    private var radius: CGFloat = 8
    private let frameArt = FrameLayerCache()
    /// A picture theme's frame in place of the fill (spec/picture-themes.md, Frames).
    private(set) var frameImage: CGImage?
    private var unframedRadius: CGFloat?

    /// Icon-only buttons sit slightly above the bevel. Text uses the full height of the face.
    var face: NSRect {
        let inset = min(text.isEmpty ? 5 : 10, floor(bounds.width / 4))
        let vertical = min(5, floor(bounds.height / 5))
        return bounds.insetBy(dx: inset, dy: vertical).offsetBy(dx: 0, dy: text.isEmpty ? (isFlipped ? -1 : 1) : 0)
    }

    override func draw(_ dirtyRect: NSRect) {
        guard let frameImage else { return super.draw(dirtyRect) }
        NSImage(cgImage: frameImage, size: bounds.size).draw(in: bounds, from: .zero, operation: .sourceOver, fraction: 1, respectFlipped: true, hints: nil)
        let area = face
        guard area.width > 0, area.height > 0 else { return }
        let title = attributedTitle
        let size = title.size()
        let icon = imagePosition == .noImage ? nil : image
        let natural = icon?.size ?? .zero
        let factor = min(1, area.height / max(1, natural.height), area.width / max(1, natural.width))
        let symbol = CGSize(width: ceil(natural.width * factor), height: ceil(natural.height * factor))
        let gap: CGFloat = icon == nil || text.isEmpty ? 0 : 4
        let width = min(area.width, symbol.width + gap + ceil(size.width))
        var x = floor(area.midX - width / 2)
        if let icon {
            let ink = contentTintColor ?? Palette.textPrimary
            let glyph = icon.withSymbolConfiguration(.init(paletteColors: [ink])) ?? icon
            let rect = CGRect(x: x, y: floor(area.midY - symbol.height / 2), width: symbol.width, height: symbol.height)
            glyph.draw(in: rect, from: .zero, operation: .sourceOver, fraction: isEnabled ? 1 : 0.5, respectFlipped: true, hints: nil)
            x += symbol.width + gap
        }
        guard !text.isEmpty, width > symbol.width + gap else { return }
        let rect = CGRect(x: x, y: area.midY - size.height / 2, width: width - symbol.width - gap, height: size.height)
        NSGraphicsContext.saveGraphicsState()
        if !isEnabled { NSGraphicsContext.current?.cgContext.setAlpha(0.5) }
        title.draw(with: rect, options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine])
        NSGraphicsContext.restoreGraphicsState()
    }
    /// Made for a place no style colors (Settings, the welcome tour), so it keeps Default's colors when it changes too.
    private let plain = Palette.isPlain
    private var settings: Bool { window is SettingsWindow && (style == .link || style == .accent) }

    init(_ title: String = "", symbol: String? = nil, style: Style, symbolSize: CGFloat = 14, label accessibility: String? = nil, action: @escaping () -> Void) {
        self.style = style
        handler = action
        text = title
        super.init(frame: .zero)
        isBordered = false
        bezelStyle = .regularSquare
        setButtonType(.momentaryChange)
        wantsLayer = true
        layer?.cornerCurve = .continuous
        focusRingType = .exterior
        if let symbol {
            image = NSImage(systemSymbolName: symbol, accessibilityDescription: accessibility ?? title)?
                .withSymbolConfiguration(.init(pointSize: symbolSize, weight: style == .accentCircle ? .semibold : .medium))
        }
        imagePosition = symbol == nil ? .noImage : title.isEmpty ? .imageOnly : .imageLeading
        imageHugsTitle = true
        font = Palette.font(ofSize: style == .link ? 10 : style == .chip ? 12 : 13, weight: style == .accent || style == .chip ? .semibold : .medium)
        switch style {
        case .icon: fixedSize = NSSize(width: 32, height: 30)
        case .tab: fixedSize = NSSize(width: 40, height: 28)
        case .accentCircle: fixedSize = NSSize(width: 44, height: 44); radius = 22; layer?.cornerCurve = .circular
        case .chip: padding = NSSize(width: 12, height: 5); radius = 7
        case .row: padding = NSSize(width: 10, height: 8)
        case .link: padding = NSSize(width: 5, height: 2); radius = 5
        default: break
        }
        layer?.cornerRadius = radius
        target = self
        self.action = #selector(invoke)
        setAccessibilityLabel(accessibility ?? title)
        if let accessibility, title.isEmpty { toolTip = accessibility }
        refresh(animated: false)
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    @objc private func invoke() { handler() }

    var outlineRole: Outline.Role? { isChoice ? .toggle : style == .tab ? .tab : style == .row ? .item : .button }
    var outlineChecked: Bool? { isChoice ? isSelectedLook : nil }
    override func isAccessibilitySelected() -> Bool { !isChoice && isSelectedLook }
    override func accessibilityRole() -> NSAccessibility.Role? { isChoice ? .radioButton : super.accessibilityRole() }
    override func accessibilityValue() -> Any? { isChoice ? NSNumber(value: isSelectedLook ? 1 : 0) : super.accessibilityValue() }

    func setSymbol(_ name: String, size: CGFloat = 14, label: String) {
        image = NSImage(systemSymbolName: name, accessibilityDescription: label)?
            .withSymbolConfiguration(.init(pointSize: size, weight: style == .accentCircle ? .semibold : .medium))
        setAccessibilityLabel(label)
        toolTip = label
    }

    /// Borderless: no bezel padding, so the frame (and its fill) is exactly the laid-out size.
    override var alignmentRectInsets: NSEdgeInsets { NSEdgeInsetsZero }

    override var intrinsicContentSize: NSSize {
        if let fixedSize { return fixedSize }
        let content = super.intrinsicContentSize
        if !plain, !text.isEmpty, !settings, let slot = frameSlot, Palette.frame(slot) != nil {
            let title = attributedTitle.size()
            let symbol = imagePosition == .noImage ? 0 : (image?.size.width ?? 0) + 4
            return NSSize(width: ceil(max(content.width, title.width + symbol) + max(12, padding.width) * 2),
                          height: ceil(max(content.height, title.height) + max(7, padding.height) * 2))
        }
        return NSSize(width: ceil(content.width + padding.width * 2), height: ceil(max(content.height, 16) + padding.height * 2))
    }

    override func updateTrackingAreas() {
        if let tracking { removeTrackingArea(tracking) }
        let area = NSTrackingArea(rect: .zero, options: [.mouseEnteredAndExited, .activeAlways, .inVisibleRect], owner: self)
        tracking = area
        addTrackingArea(area)
        super.updateTrackingAreas()
    }
    override func mouseEntered(with event: NSEvent) { hovering = isEnabled; refresh(animated: true) } // a disabled button does not light up
    override var isEnabled: Bool {
        didSet {
            guard oldValue != isEnabled else { return }
            if let window { hovering = isEnabled && bounds.contains(convert(window.mouseLocationOutsideOfEventStream, from: nil)) } else { hovering = false }
            refresh(animated: false)
        }
    }
    override func mouseExited(with event: NSEvent) { hovering = false; refresh(animated: true) }
    override func mouseDown(with event: NSEvent) {
        guard isEnabled else { return } // a disabled button gives no press feedback either
        pressing = true
        refresh(animated: false)
        if pressScale != 1 { Motion.press(self, down: true, scale: pressScale) }
        super.mouseDown(with: event)
        if pressScale != 1 { Motion.press(self, down: false, scale: pressScale) }
        pressing = false
        if let window { hovering = bounds.contains(convert(window.mouseLocationOutsideOfEventStream, from: nil)) }
        refresh(animated: true)
    }
    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        if settings && style == .link { font = .systemFont(ofSize: 13, weight: .medium) }
        if settings || hovering || pressing { hovering = false; pressing = false; refresh(animated: false) }
        else if Palette.pictures != nil || frameImage != nil { refresh(animated: false) } // a frame needs the display's scale
    }
    override func setFrameSize(_ newSize: NSSize) {
        super.setFrameSize(newSize)
        // A frame is drawn at the button's size.
        if !plain, Palette.pictures != nil || frameImage != nil { refresh(animated: false) }
    }
    var focusRadius: CGFloat { radius }
    override var focusRingMaskBounds: NSRect { bounds }
    override func drawFocusRingMask() {
        NSBezierPath(roundedRect: bounds, xRadius: radius, yRadius: radius).fill()
    }

    override func viewDidChangeEffectiveAppearance() {
        super.viewDidChangeEffectiveAppearance()
        if settings { refresh(animated: false) }
    }

    private func refresh(animated: Bool) {
        if settings {
            effectiveAppearance.performAsCurrentDrawingAppearance { paint(animated: animated) }
        } else if plain { Palette.plain { paint(animated: animated) } } else { paint(animated: animated) }
    }

    private var frameSlot: String? {
        switch style {
        case .accent, .accentCircle: return "accent"
        case .plain, .icon: return "control"
        case .chip: return isSelectedLook ? "accent" : "control"
        default: return nil
        }
    }

    private static func rgb(_ color: NSColor) -> NotchTheme.Color? {
        guard let rgb = color.usingColorSpace(.sRGB) else { return nil }
        return .init(red: Int((rgb.redComponent * 255).rounded()), green: Int((rgb.greenComponent * 255).rounded()),
                     blue: Int((rgb.blueComponent * 255).rounded()))
    }

    private static func ink(on color: NSColor) -> NSColor {
        guard let fill = rgb(color) else { return .white }
        return fill.contrast(.black) > fill.contrast(.white) ? .black : .white
    }

    static func settingsLink(_ link: NSColor, background: NSColor, ink: NSColor) -> NSColor {
        guard let base = rgb(link), let surface = rgb(background), base.contrast(surface) < 4.5,
              let label = rgb(ink) else { return link }
        let target = surface.mix(label, Double(ink.alphaComponent))
        for step in 1...100 {
            let candidate = base.mix(target, Double(step) / 100)
            if candidate.contrast(surface) >= 4.5 { return Palette.color(candidate) }
        }
        return Self.ink(on: background)
    }

    private func paint(animated: Bool) {
        let fill: NSColor?
        var foreground = tint.map(Palette.foreground) ?? Palette.textPrimary
        switch style {
        case .accent, .accentCircle:
            if settings {
                let accent = NSColor.controlAccentColor
                let color = accent.shadow(withLevel: pressing ? 0.2 : hovering ? 0.08 : 0) ?? accent
                fill = color
                foreground = Self.ink(on: color)
            } else {
                let accent = Palette.accent
                fill = pressing ? accent.blended(withFraction: 0.2, of: .black) : hovering ? Palette.accentHover : accent
                foreground = Palette.onAccent
            }
        case .plain:
            fill = pressing ? Palette.controlPressed : hovering ? Palette.controlHover : Palette.control
        case .chip:
            fill = isSelectedLook ? Palette.accentSoft : pressing ? Palette.controlPressed : hovering ? Palette.control : nil
            foreground = isSelectedLook || hovering ? Palette.textPrimary : Palette.textSecondary
        case .tab:
            fill = pressing ? Palette.control : nil
            foreground = isSelectedLook ? Palette.accent : hovering ? Palette.textPrimary : Palette.textSecondary
            // On the accent frame of the selected tab, as on the accent.
            if isSelectedLook, !plain, Palette.frame("accent") != nil { foreground = Palette.onAccent }
        case .link where settings:
            fill = nil
            foreground = Self.settingsLink(.linkColor, background: .windowBackgroundColor, ink: .labelColor)
        case .link:
            fill = pressing ? Palette.controlPressed : hovering ? Palette.controlHover : nil
            // Accent, like links elsewhere (Windows LinkButton); a lighter accent on hover, as the accent button does.
            if tint == nil { foreground = hovering || pressing ? Palette.accentHover : Palette.accent }
        case .icon, .row:
            fill = pressing ? Palette.controlPressed : hovering ? Palette.controlHover : nil
            if style == .icon, tint == nil { foreground = hovering ? Palette.textPrimary : Palette.textSecondary }
        }
        // A picture theme's frame in place of the fill (spec/picture-themes.md, Frames), also at rest.
        let slot = frameSlot
        // Drawn under the title in `draw`: the button draws its title into its layer's contents.
        let art = slot.flatMap { slot in
            plain || settings || bounds.width <= 0 ? nil : frameArt.image(slot, size: bounds.size, scale: window?.backingScaleFactor ?? 2,
                                                              tint: pressing ? .pressed : hovering ? .hover(PictureTheme.hover) : nil)
        }
        if art !== frameImage {
            if (art == nil) != (frameImage == nil), !text.isEmpty { invalidateIntrinsicContentSize() }
            // The supplied picture defines the corners, even for a normally circular button.
            if let layer {
                if art != nil {
                    if unframedRadius == nil { unframedRadius = layer.cornerRadius }
                    layer.cornerRadius = 0
                } else if let unframedRadius {
                    layer.cornerRadius = unframedRadius
                    self.unframedRadius = nil
                }
            }
            frameImage = art
            needsDisplay = true
        }
        if art != nil {
            layer?.backgroundColor = nil
            if slot == "accent" { foreground = Palette.onAccent }
        } else {
            let color = fill?.cgColor
            if animated, let layer { Motion.animate(0.12) { layer.backgroundColor = color } } else { layer?.backgroundColor = color }
        }
        contentTintColor = foreground
        let paragraph = NSMutableParagraphStyle()
        paragraph.alignment = style == .row ? .left : .center
        if art != nil { paragraph.lineBreakMode = .byTruncatingTail }
        var attributes: [NSAttributedString.Key: Any] = [
            .foregroundColor: foreground, .font: font ?? Palette.font(ofSize: 13), .paragraphStyle: paragraph
        ]
        if settings && style == .link && (hovering || pressing) { attributes[.underlineStyle] = NSUnderlineStyle.single.rawValue }
        attributedTitle = NSAttributedString(string: text, attributes: attributes)
    }
}

// MARK: - Notch controls

/// Icon tab strip with one sliding indicator behind the buttons (Windows TabStrip). In edit mode
/// the movable tabs (after `fixed`) jiggle and drag sideways to reorder; a press without a drag
/// still opens the tab.
final class TabBar: FillView {
    private var buttons: [HoverButton]
    private let indicator = FillView(fill: Palette.controlHover, stroke: Palette.stroke, radius: 9)
    private(set) var selected: Int
    private let changed: (Int) -> Void
    /// Original indices in their new order, after a drag.
    var reordered: (([Int]) -> Void)?
    var fixed = 2
    var editing = false { didSet { if oldValue != editing { applyEditing() } } }
    private var order: [Int]
    /// The dragged tab's place, where the press began, and where on the tab it was grabbed.
    private var drag: (position: Int, start: CGFloat, grab: CGFloat, moved: Bool)?
    private var tracker = VelocityTracker()
    private static let gap: CGFloat = 2, inset: CGFloat = 3
    private var item = NSSize(width: 40, height: 28)
    /// The widest the strip may be. Its tabs get narrower together to stay within it, but never narrower than they are tall.
    var room: CGFloat = .infinity {
        didSet {
            guard room != oldValue else { return }
            let count = CGFloat(buttons.count), free = room - Self.inset * 2 - (count - 1) * Self.gap
            item.width = min(40, max(item.height, floor(free / max(1, count))))
            invalidateIntrinsicContentSize()
            needsLayout = true
        }
    }

    init(items: [(id: String, symbol: String, title: String)], selected: Int, changed: @escaping (Int) -> Void) {
        self.selected = selected
        self.changed = changed
        var made: [HoverButton] = []
        for (index, item) in items.enumerated() {
            let button = HoverButton(symbol: item.symbol, style: .tab, symbolSize: 14, label: item.title) { changed(index) }
            button.identifier = NSUserInterfaceItemIdentifier("tab-" + item.id)
            made.append(button)
        }
        buttons = made
        order = Array(items.indices)
        super.init(fill: Palette.control, radius: 12)
        frameSlot = "tabs"
        indicator.frameSlot = "accent"
        addSubview(indicator)
        buttons.forEach(addSubview)
        setAccessibilityElement(true)
        setAccessibilityRole(.tabGroup)
        setAccessibilityLabel(L.t("shell.panel-tabs"))
        select(selected, animated: false)
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    override var intrinsicContentSize: NSSize {
        let count = CGFloat(buttons.count)
        return NSSize(width: Self.inset * 2 + count * item.width + max(0, count - 1) * Self.gap, height: item.height + Self.inset * 2)
    }
    private func frame(at position: Int) -> NSRect {
        NSRect(x: Self.inset + CGFloat(position) * (item.width + Self.gap), y: Self.inset, width: item.width, height: item.height)
    }
    private func position(of index: Int) -> Int { order.firstIndex(of: index) ?? index }

    override func layout() {
        super.layout()
        for (position, index) in order.enumerated() where drag?.position != position { buttons[index].frame = frame(at: position) }
        indicator.frame = frame(at: position(of: selected))
    }

    func select(_ index: Int, animated: Bool) {
        guard buttons.indices.contains(index) else { return }
        selected = index
        for (offset, button) in buttons.enumerated() { button.isSelectedLook = offset == index }
        let target = frame(at: position(of: index))
        let from = indicator.frame
        indicator.frame = target
        // A click carries no momentum, so the indicator glides over without overshooting; rapid
        // clicks add up rather than restart.
        if animated { Motion.settle(indicator, from: CGPoint(x: from.minX - target.minX, y: 0)) }
        else { indicator.layer?.removeAllAnimations() } // a shortcut lands at once, even mid-glide
    }

    private func applyEditing() {
        for (position, index) in order.enumerated() {
            let layer = buttons[index].layer
            layer?.removeAnimation(forKey: "jiggle")
            guard editing, position >= fixed, Motion.enabled, let bounds = layer?.bounds else { continue }
            func tilt(_ degrees: CGFloat) -> NSValue {
                var t = CATransform3DMakeTranslation(bounds.midX, bounds.midY, 0)
                t = CATransform3DRotate(t, degrees * .pi / 180, 0, 0, 1)
                return NSValue(caTransform3D: CATransform3DTranslate(t, -bounds.midX, -bounds.midY, 0))
            }
            let jiggle = CAKeyframeAnimation(keyPath: "transform")
            jiggle.values = [tilt(-2.5), tilt(2.5), tilt(-2.5)]
            // Additive, so a tab still settling from a drop keeps moving while it jiggles.
            jiggle.isAdditive = true
            jiggle.duration = 0.26
            jiggle.repeatCount = .infinity
            jiggle.timeOffset = Double(position) * 0.05
            layer?.add(jiggle, forKey: "jiggle")
        }
    }

    override func hitTest(_ point: NSPoint) -> NSView? {
        guard editing else { return super.hitTest(point) }
        return frame.contains(point) ? self : nil
    }

    override func mouseDown(with event: NSEvent) {
        guard editing else { return super.mouseDown(with: event) }
        let point = convert(event.locationInWindow, from: nil)
        let position = max(0, min(order.count - 1, Int((point.x - Self.inset) / (item.width + Self.gap))))
        drag = (position, point.x, point.x - frame(at: position).minX, false)
        tracker = VelocityTracker()
        tracker.add(point, at: event.timestamp)
    }

    override func mouseDragged(with event: NSEvent) {
        guard var current = drag, current.position >= fixed else { return }
        let point = convert(event.locationInWindow, from: nil)
        tracker.add(point, at: event.timestamp)
        let x = point.x
        guard current.moved || abs(x - current.start) > 4 else { return }
        let button = buttons[order[current.position]]
        if !current.moved { Motion.lift(button, scale: 1.08) }
        current.moved = true
        // Held where it was grabbed; past the movable tabs it resists instead of stopping dead.
        let bounds = frame(at: fixed).minX...frame(at: order.count - 1).minX
        button.frame.origin.x = Fluid.rubberband(x - current.grab, in: bounds, dimension: item.width / 2)
        let target = max(fixed, min(order.count - 1, Int((button.frame.midX - Self.inset) / (item.width + Self.gap))))
        if target != current.position {
            order.insert(order.remove(at: current.position), at: target)
            current.position = target
            drag = current
            Motion.animate(0.18) { self.needsLayout = true; self.layoutSubtreeIfNeeded() }
        }
        drag = current
    }

    override func mouseUp(with event: NSEvent) {
        guard let current = drag else { return }
        drag = nil
        if current.moved {
            // Dropped into its place, carrying on at the pointer's speed.
            let button = buttons[order[current.position]]
            let place = frame(at: current.position)
            let release = button.frame.minX - place.minX
            button.frame = place
            Motion.settle(button, from: CGPoint(x: release, y: 0), velocity: CGVector(dx: tracker.velocity(at: event.timestamp).dx, dy: 0))
            needsLayout = true
            applyEditing()
            reordered?(order)
        } else {
            changed(order[current.position])
        }
    }
}

/// Preset chips (5 / 15 / 25 / 50), a radio-style choice. The chosen chip uses the soft accent fill.
/// A chip is as wide as its text asks for; in a row too short for that, all get narrower together and equally wide.
final class ChipPicker: NSView {
    private var chips: [(value: Int, button: HoverButton)] = []
    private var chosen: Int?
    private static let gap: CGFloat = 4, least: CGFloat = 44

    init(values: [Int], format: (Int) -> String, label: (Int) -> String, changed: @escaping (Int) -> Void) {
        super.init(frame: .zero)
        for value in values {
            let chip = HoverButton(format(value), style: .chip, label: label(value)) { changed(value) }
            chip.isChoice = true
            chips.append((value, chip))
            addSubview(chip)
        }
        setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        setContentHuggingPriority(.defaultHigh, for: .vertical)
        setAccessibilityElement(true)
        setAccessibilityRole(.radioGroup)
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    private var gaps: CGFloat { CGFloat(max(0, chips.count - 1)) * Self.gap }
    private var widths: [CGFloat] { chips.map { max(Self.least, $0.button.intrinsicContentSize.width) } }

    override var intrinsicContentSize: NSSize {
        NSSize(width: widths.reduce(gaps, +), height: chips.map(\.button.intrinsicContentSize.height).max() ?? 0)
    }

    override func layout() {
        super.layout()
        var widths = self.widths
        if bounds.width < widths.reduce(gaps, +) - 0.5 {
            widths = widths.map { _ in max(0, floor((bounds.width - gaps) / CGFloat(chips.count))) }
        }
        var x: CGFloat = 0
        for (chip, width) in zip(chips, widths) {
            chip.button.frame = NSRect(x: x, y: 0, width: width, height: bounds.height)
            x += width + Self.gap
        }
    }

    func select(_ value: Int?) {
        guard value != chosen else { return } // asked every second while a timer runs
        chosen = value
        for chip in chips { chip.button.isSelectedLook = chip.value == value }
        // A theme can have a frame for one look only, and a framed chip is larger.
        invalidateIntrinsicContentSize()
        needsLayout = true
    }
}

/// Circular progress (track plus accent arc). Updates only when told to; it never animates by itself.
final class ProgressRing: NSView {
    private let track = CAShapeLayer()
    private let arc = CAShapeLayer()
    var lineWidth: CGFloat { didSet { needsLayout = true } }
    var color: NSColor = Palette.accent { didSet { needsDisplay = true } }

    init(lineWidth: CGFloat) {
        self.lineWidth = lineWidth
        super.init(frame: .zero)
        wantsLayer = true
        for shape in [track, arc] {
            shape.fillColor = nil
            shape.lineCap = .round
            layer?.addSublayer(shape)
        }
        arc.strokeEnd = 1
        setAccessibilityElement(false)
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    // Colors resolve with the ring's own appearance: beside a camera housing it stands on black even on light glass.
    override var wantsUpdateLayer: Bool { true }
    override func updateLayer() {
        let light = Palette.isLight && effectiveAppearance.name != NSAppearance.Name.vibrantDark
        effectiveAppearance.performAsCurrentDrawingAppearance {
            track.strokeColor = NSColor(white: light ? 0 : 1, alpha: 0.12).cgColor
            arc.strokeColor = color.cgColor
        }
    }

    override func layout() {
        super.layout()
        let inset = lineWidth / 2
        let rect = bounds.insetBy(dx: inset, dy: inset)
        // Start at 12 o'clock and run clockwise.
        var transform = CGAffineTransform(translationX: bounds.midX, y: bounds.midY).rotated(by: .pi / 2).scaledBy(x: 1, y: -1)
        let path = CGPath(ellipseIn: rect.offsetBy(dx: -bounds.midX, dy: -bounds.midY), transform: &transform)
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        for shape in [track, arc] {
            shape.frame = bounds
            shape.path = path
            shape.lineWidth = lineWidth
        }
        CATransaction.commit()
    }

    func set(progress: CGFloat, animated: Bool) {
        let value = min(1, max(0, progress))
        guard abs(arc.strokeEnd - value) > 0.0001 else { return }
        CATransaction.begin()
        CATransaction.setDisableActions(!(animated && Motion.enabled))
        CATransaction.setAnimationDuration(0.35)
        CATransaction.setAnimationTimingFunction(Motion.easeOut)
        arc.strokeEnd = value
        CATransaction.commit()
    }
}

/// Thin linear progress bar.
final class ProgressBar: FillView {
    private let bar = FillView(fill: Palette.accent, radius: 2)
    private var progress: CGFloat = 0

    init() {
        super.init(fill: Palette.control, radius: 2)
        frameSlot = "track"
        bar.frameSlot = "fill"
        addSubview(bar)
        heightAnchor.constraint(equalToConstant: 4).isActive = true
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    override func layout() {
        super.layout()
        bar.frame = NSRect(x: 0, y: 0, width: bounds.width * progress, height: bounds.height)
    }
    func set(progress value: CGFloat, animated: Bool) {
        let clamped = min(1, max(0, value))
        guard abs(clamped - progress) > 0.0001 else { return }
        progress = clamped
        let target = NSRect(x: 0, y: 0, width: bounds.width * clamped, height: bounds.height)
        if animated { Motion.animate(0.35) { bar.frame = target } } else { bar.frame = target }
    }
}

// MARK: - Settings building blocks (system appearance)

enum SettingsStyle {
    static let groupFill = NSColor(name: nil) { appearance in
        appearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua ? NSColor(white: 1, alpha: 0.045) : NSColor(white: 1, alpha: 0.65)
    }
    static let groupStroke = NSColor(name: nil) { appearance in
        appearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua ? NSColor(white: 1, alpha: 0.07) : NSColor(white: 0, alpha: 0.07)
    }
    /// Width available to a row's text when the settings content column is `contentWidth` wide.
    static func textWidth(contentWidth: CGFloat, control: NSView?) -> CGFloat {
        contentWidth - 28 - (control.map { $0.fittingSize.width + 20 } ?? 0)
    }
}

/// A System Settings–style row: title and optional detail on the left, control on the right.
func settingsRow(_ title: String, detail: String? = nil, control: NSView? = nil, width: CGFloat, detailLabel onDetail: ((NSTextField) -> Void)? = nil) -> NSView {
    let available = SettingsStyle.textWidth(contentWidth: width, control: control)
    // An untitled row (a follow-up action under the row above) starts with its detail.
    var text: [NSView] = []
    if !title.isEmpty {
        let titleLabel = label(title, size: 13)
        titleLabel.preferredMaxLayoutWidth = available
        text.append(titleLabel)
    }
    if let detail {
        let detailLabel = label(detail, size: 11, color: .secondaryLabelColor)
        detailLabel.preferredMaxLayoutWidth = available
        text.append(detailLabel)
        onDetail?(detailLabel)
    }
    let left = column(text, spacing: 3)
    left.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
    let content = row(control.map { [left, spacer(), $0] } ?? [left, spacer()], spacing: 12)
    let container = NSView()
    embed(content, in: container, inset: NSEdgeInsets(top: 10, left: 14, bottom: 10, right: 14), fill: true)
    container.heightAnchor.constraint(greaterThanOrEqualToConstant: 44).isActive = true
    container.setAccessibilityElement(false)
    return container
}

/// Rows grouped into one rounded box with hairline separators. A separator shows only between two
/// visible rows, so hiding a row (or an empty note) never leaves two lines stacked.
func settingsGroup(_ rows: [NSView], header: String? = nil, footer: String? = nil, width: CGFloat) -> NSView {
    let box = SettingsGroupBox(rows: rows)
    var outer: [NSView] = []
    if let header {
        let title = label(header, size: 13, weight: .semibold)
        outer.append(title)
    }
    outer.append(box)
    if let footer {
        let note = label(footer, size: 11, color: .secondaryLabelColor)
        note.preferredMaxLayoutWidth = width - 8
        let wrap = NSView()
        embed(note, in: wrap, inset: NSEdgeInsets(top: 0, left: 4, bottom: 0, right: 4), fill: true)
        outer.append(wrap)
    }
    let group = column(outer, spacing: 8)
    box.widthAnchor.constraint(equalToConstant: width).isActive = true
    return group
}

/// The rounded box of a settings group. Each row after the first has a separator above it, shown
/// only while that row and some row before it are visible; it follows rows hidden or shown later.
final class SettingsGroupBox: FillView {
    private let rows: [NSView]
    private var separators: [NSView] = []
    private var observations: [NSKeyValueObservation] = []

    init(rows: [NSView]) {
        self.rows = rows
        super.init(fill: SettingsStyle.groupFill, stroke: SettingsStyle.groupStroke, radius: 10)
        var items: [NSView] = []
        for (index, item) in rows.enumerated() {
            if index > 0 {
                let separator = NSBox()
                separator.boxType = .separator
                let inset = NSView()
                embed(separator, in: inset, inset: NSEdgeInsets(top: 0, left: 14, bottom: 0, right: 14), fill: true)
                items.append(inset)
                separators.append(inset)
            }
            items.append(item)
        }
        let stack = column(items, spacing: 0)
        stack.detachesHiddenViews = true
        embed(stack, in: self, inset: 0, fill: true)
        items.forEach { $0.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true }
        observations = rows.map { $0.observe(\.isHidden) { [weak self] _, _ in self?.updateSeparators() } }
        updateSeparators()
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    private func updateSeparators() {
        guard let first = rows.first else { return }
        var seenVisible = !first.isHidden
        for (index, row) in rows.enumerated().dropFirst() {
            separators[index - 1].isHidden = row.isHidden || !seenVisible
            if !row.isHidden { seenVisible = true }
        }
    }
}

/// A wrapping note inside a settings group (a check or test result). Its row hides while the
/// text is empty, so an unused note adds neither space nor a separator.
func settingsNote(_ text: String = "", width: CGFloat) -> (row: NSView, note: NSTextField) {
    let note = SettingsNoteField(wrappingLabelWithString: text)
    note.font = Palette.font(ofSize: 11)
    note.textColor = .secondaryLabelColor
    note.isSelectable = false
    note.preferredMaxLayoutWidth = width - 30
    let row = NSView()
    embed(note, in: row, inset: NSEdgeInsets(top: 0, left: 14, bottom: 8, right: 14), fill: true)
    note.updateRow()
    return (row, note)
}

final class SettingsNoteField: NSTextField {
    override var stringValue: String { didSet { updateRow() } }
    func updateRow() { superview?.isHidden = stringValue.isEmpty }
}

/// Native switch with a closure.
final class ActionSwitch: NSSwitch {
    var changed: (Bool) -> Void
    init(_ title: String, value: Bool, changed: @escaping (Bool) -> Void) {
        self.changed = changed
        super.init(frame: .zero)
        state = value ? .on : .off
        controlSize = .small
        target = self
        action = #selector(toggle)
        setAccessibilityLabel(title)
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
    @objc private func toggle() { changed(state == .on) }
}

/// Native pop-up button with a closure.
final class ActionPopUp: NSPopUpButton {
    var changed: (Int) -> Void
    init(_ title: String, items: [String], selected: Int, changed: @escaping (Int) -> Void) {
        self.changed = changed
        super.init(frame: .zero, pullsDown: false)
        addItems(withTitles: items)
        selectItem(at: selected)
        target = self
        action = #selector(pick)
        setAccessibilityLabel(title)
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
    @objc private func pick() { changed(indexOfSelectedItem) }
}

/// Horizontal level slider for the dark notch (Windows Slider style): soft track, accent fill and a
/// light knob. Native NSSlider renders inactive in a non-key panel, which is how the notch usually
/// is while hovered. Click or drag anywhere on the track; arrow keys step; VoiceOver sees a slider.
final class LevelSlider: NSControl {
    var value: Double = 0 { didSet { value = min(maxValue, max(0, value)); needsLayout = true } }
    var maxValue: Double = 100
    var step: Double = 2
    var changed: ((Double) -> Void)?
    /// True while the mouse holds the knob.
    private(set) var tracking = false
    var dimmed = false { didSet { if oldValue != dimmed { Motion.animate(0.14) { fill.animator().alphaValue = dimmed ? 0.4 : 1 } } } }
    private let track = FillView(fill: Palette.control, radius: 2)
    private let fill = FillView(fill: Palette.accent, radius: 2)
    private let knob = FillView(fill: Palette.textPrimary, radius: 7)

    init(label: String) {
        super.init(frame: .zero)
        wantsLayer = true
        [track, fill, knob].forEach(addSubview)
        (track.frameSlot, fill.frameSlot, knob.frameSlot) = ("track", "fill", "thumb")
        knob.layer?.shadowOpacity = 0.35
        knob.layer?.shadowRadius = 2
        knob.layer?.shadowOffset = CGSize(width: 0, height: -1)
        heightAnchor.constraint(equalToConstant: 18).isActive = true
        setAccessibilityElement(true)
        setAccessibilityRole(.slider)
        setAccessibilityLabel(label)
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    override var acceptsFirstResponder: Bool { isEnabled }
    override var isEnabled: Bool { didSet { alphaValue = isEnabled ? 1 : 0.4 } }

    override func layout() {
        super.layout()
        let inset: CGFloat = 7, y = bounds.midY
        let width = max(0, bounds.width - inset * 2)
        let x = inset + width * CGFloat(maxValue > 0 ? value / maxValue : 0)
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        track.frame = NSRect(x: inset, y: y - 2, width: width, height: 4)
        fill.frame = NSRect(x: inset, y: y - 2, width: x - inset, height: 4)
        knob.frame = NSRect(x: x - 7, y: y - 7, width: 14, height: 14)
        CATransaction.commit()
    }

    override func mouseDown(with event: NSEvent) {
        guard isEnabled else { return }
        // The knob swells while held, so the grip reads before anything moves.
        Motion.press(knob, down: true, scale: 1.15)
        tracking = true
        defer { tracking = false }
        track(event)
        while let next = window?.nextEvent(matching: [.leftMouseDragged, .leftMouseUp]) {
            track(next)
            if next.type == .leftMouseUp { break }
        }
        Motion.press(knob, down: false, scale: 1.15)
    }

    private func track(_ event: NSEvent) {
        let point = convert(event.locationInWindow, from: nil)
        let fraction = Double((point.x - 7) / max(1, bounds.width - 14))
        set((fraction * maxValue).rounded())
    }

    override func keyDown(with event: NSEvent) {
        switch event.specialKey {
        case .leftArrow?, .downArrow?: set(value - step)
        case .rightArrow?, .upArrow?: set(value + step)
        default: super.keyDown(with: event)
        }
    }

    private func set(_ next: Double) {
        let clamped = min(maxValue, max(0, next))
        guard clamped != value else { return }
        value = clamped
        changed?(clamped)
    }

    override func accessibilityValue() -> Any? { "\(Int(value))%" }
    override func accessibilityPerformIncrement() -> Bool { set(value + step); return true }
    override func accessibilityPerformDecrement() -> Bool { set(value - step); return true }
}

// MARK: - Closure actions

/// Target-action adapter for a closure. Controls hold their target weakly, so `NSControl.onAction`
/// attaches the adapter to the control and it lives exactly as long as the control does.
final class ClosureTarget: NSObject {
    private let handler: () -> Void
    init(_ handler: @escaping () -> Void) { self.handler = handler }
    @objc func run() { handler() }
}

private var closureTargetKey = 0

extension NSControl {
    /// Runs `handler` when the control fires its action.
    func onAction(_ handler: @escaping () -> Void) {
        let target = ClosureTarget(handler)
        self.target = target
        self.action = #selector(ClosureTarget.run)
        objc_setAssociatedObject(self, &closureTargetKey, target, .OBJC_ASSOCIATION_RETAIN)
    }
}

/// A push button that runs a closure: small and rounded unless told otherwise.
func actionButton(_ title: String, size: NSControl.ControlSize = .small, bezel: NSButton.BezelStyle = .rounded, _ action: @escaping () -> Void) -> NSButton {
    let button = NSButton(title: title, target: nil, action: nil)
    button.bezelStyle = bezel
    button.controlSize = size
    button.onAction(action)
    return button
}

/// A view whose origin is the top-left corner, for scroll-view documents laid out top to bottom.
final class FlippedView: NSView {
    override var isFlipped: Bool { true }
}
