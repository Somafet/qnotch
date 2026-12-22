import AppKit

final class SettingsDisclosure: NSButton {
    let section = FlippedView()
    private let height: NSLayoutConstraint
    private let fullHeight: CGFloat
    private var expanded: Bool
    private var progress: CGFloat
    private(set) var angle: CGFloat = 0
    private var animation: Timer?

    init(_ title: String, content: NSView, expanded: Bool, changed: @escaping (Bool) -> Void) {
        self.expanded = expanded
        progress = expanded ? 1 : 0
        let dimensions = content.fittingSize
        fullHeight = dimensions.height + 8
        height = section.heightAnchor.constraint(equalToConstant: 0)
        super.init(frame: .zero)
        self.title = title
        font = .systemFont(ofSize: 13, weight: .medium)
        isBordered = false
        focusRingType = .exterior
        setAccessibilityLabel(title)
        setAccessibilityRole(.disclosureTriangle)
        size(self, width: dimensions.width, height: 24)
        size(section, width: dimensions.width)
        section.wantsLayer = true
        section.layer?.masksToBounds = true
        section.addSubview(content)
        content.translatesAutoresizingMaskIntoConstraints = false
        NSLayoutConstraint.activate([
            height, content.leadingAnchor.constraint(equalTo: section.leadingAnchor),
            content.topAnchor.constraint(equalTo: section.topAnchor, constant: 8)
        ])
        apply(fade: false)
        onAction { [weak self] in
            guard let self else { return }
            self.window?.makeFirstResponder(self)
            self.expanded.toggle()
            changed(self.expanded)
            self.animate()
            NSAccessibility.post(element: self, notification: .valueChanged)
        }
    }

    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    override var acceptsFirstResponder: Bool { true }
    override func isAccessibilityExpanded() -> Bool { expanded }

    override func keyDown(with event: NSEvent) {
        switch event.keyCode {
        case 36, 49, 76: if !event.isARepeat { performClick(nil) }
        default: super.keyDown(with: event)
        }
    }

    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        if window == nil { animation?.invalidate(); animation = nil }
    }

    private func animate() {
        animation?.invalidate()
        let fade = !Motion.enabled
        let start = CACurrentMediaTime(), from = progress, to: CGFloat = expanded ? 1 : 0
        let duration = (fade ? 0.12 : 0.18) * abs(to - from)
        apply(fade: fade)
        guard duration > 0 else { return }
        let timer = Timer(timeInterval: 1.0 / 120, repeats: true) { [weak self] timer in
            guard let self else { timer.invalidate(); return }
            let t = min(1, (CACurrentMediaTime() - start) / duration)
            self.progress = t == 1 ? to : from + (to - from) * t * t * (3 - 2 * t)
            self.apply(fade: fade)
            if t == 1 { timer.invalidate(); self.animation = nil }
        }
        animation = timer
        RunLoop.main.add(timer, forMode: .common)
    }

    private func apply(fade: Bool) {
        angle = fade ? (expanded ? 90 : 0) : 90 * progress
        height.constant = fade && (expanded || progress > 0) ? fullHeight : fullHeight * progress
        section.alphaValue = fade ? progress : 1
        section.subviews.first?.isHidden = height.constant == 0
        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        let text = NSAttributedString(string: title, attributes: [.font: font ?? NSFont.systemFont(ofSize: 13), .foregroundColor: NSColor.labelColor])
        text.draw(at: NSPoint(x: 19, y: bounds.midY - text.size().height / 2))
        NSGraphicsContext.saveGraphicsState()
        let transform = NSAffineTransform()
        transform.translateX(by: 7, yBy: bounds.midY)
        transform.rotate(byDegrees: isFlipped ? angle : -angle)
        transform.concat()
        let arrow = NSBezierPath()
        arrow.move(to: NSPoint(x: -2, y: -4))
        arrow.line(to: NSPoint(x: 2, y: 0))
        arrow.line(to: NSPoint(x: -2, y: 4))
        arrow.lineWidth = 2
        arrow.lineCapStyle = .round
        arrow.lineJoinStyle = .round
        NSColor.secondaryLabelColor.setStroke()
        arrow.stroke()
        NSGraphicsContext.restoreGraphicsState()
    }
}
