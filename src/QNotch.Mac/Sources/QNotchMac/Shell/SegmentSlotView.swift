import AppKit

/// Keeps contribution identity and interaction attached to the real view when WingFit moves it.
final class SegmentSlotView: NSControl {
    var owner: String?
    var segmentID = ""
    var activate: (() -> Void)?

    /// Fit the live content first. Only the space left in its wing can be used by a frame.
    private var margins: [NSLayoutConstraint] = []
    private let frameArt = FrameLayerCache()
    private(set) var keySlot: String?

    func installKey(_ segment: NSView) {
        segment.translatesAutoresizingMaskIntoConstraints = false
        addSubview(segment)
        margins = [segment.leadingAnchor.constraint(equalTo: leadingAnchor),
                   trailingAnchor.constraint(equalTo: segment.trailingAnchor),
                   segment.topAnchor.constraint(equalTo: topAnchor),
                   bottomAnchor.constraint(equalTo: segment.bottomAnchor)]
        NSLayoutConstraint.activate(margins)
    }

    func fitKey(padding: CGFloat, height: CGFloat) {
        guard !margins.isEmpty, let segment = subviews.first else { return }
        let vertical = min(3, floor((height - segment.fittingSize.height) / 2))
        let framed = padding >= 2 && vertical >= 2
        let live = segment as? KeySegment
        let highlighted = framed && live?.needsAttention == true
        live?.onAccentKey = highlighted
        let slot: String? = framed ? (highlighted ? "accent" : "control") : nil
        if keySlot != slot { keySlot = slot; needsDisplay = true }
        for (inset, space) in zip(margins, [padding, padding, vertical - 1, vertical + 1]) {
            let value = framed ? space : 0
            if inset.constant != value { inset.constant = value }
        }
    }

    override func draw(_ dirtyRect: NSRect) {
        guard let keySlot else { return super.draw(dirtyRect) }
        if let frame = frameArt.image(keySlot, size: bounds.size, scale: window?.backingScaleFactor ?? 2) {
            NSImage(cgImage: frame, size: bounds.size).draw(in: bounds, from: .zero, operation: .sourceOver, fraction: 1, respectFlipped: true, hints: nil)
        } else {
            (keySlot == "accent" ? Palette.accent : Palette.control).setFill()
            NSBezierPath(roundedRect: bounds, xRadius: 5, yRadius: 5).fill()
        }
    }

    override var acceptsFirstResponder: Bool { activate != nil && !isHiddenOrHasHiddenAncestor }
    override func hitTest(_ point: NSPoint) -> NSView? {
        guard let hit = super.hitTest(point) else { return nil }
        return activate == nil ? hit : self
    }
    override func mouseDown(with event: NSEvent) { activate?() }
    override func keyDown(with event: NSEvent) {
        if event.modifierFlags.intersection([.command, .control, .option]).isEmpty,
           [" ", "\r"].contains(event.charactersIgnoringModifiers ?? "") { activate?() }
        else { super.keyDown(with: event) }
    }
    override func accessibilityPerformPress() -> Bool {
        guard let activate, !isHiddenOrHasHiddenAncestor else { return false }
        activate()
        return true
    }
}
