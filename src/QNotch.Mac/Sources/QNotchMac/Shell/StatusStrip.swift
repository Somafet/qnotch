import AppKit
import QNotchMacCore

/// What a peek says.
struct PeekLine {
    let symbol: String
    let tint: NSColor
    let leading: String
    let trailing: String
    /// In place of the trailing text: a battery ring (spec/headphones.md, Battery ring).
    var gauge: PeekGauge? = nil
}

/// The status views of one collapsed notch: the segments' slots in their wings or in the floating
/// pill, and a peek's line. Building runs every contribution's `makeView`.
final class StatusStrip {
    private(set) var leading = NSStackView()
    private(set) var trailing = NSStackView()
    private(set) var pill = NSStackView()
    private(set) var peekLeft = NSStackView(), peekRight = NSStackView()
    /// Each wing's own segment slots, in contribution order, wherever they are shown now.
    private var leadingSlots: [SegmentSlotView] = [], trailingSlots: [SegmentSlotView] = []
    private var pillIdle = NSView()
    private var keys = false
    /// A picture theme's line in place of the segments (spec/picture-themes.md, The pill); nil shows the segments.
    private(set) var stateLine: StateLine?
    /// The room a picture theme keeps free at the left and the right end, for its parts.
    private(set) var room = (start: CGFloat(0), end: CGFloat(0))

    var clusters: [NSStackView] { [leading, trailing, pill] }

    /// `activate`: a segment with a destination was pressed.
    func build(_ segments: Registry<SegmentContribution>, opacity: CGFloat, activate: @escaping (String) -> Void) {
        for view in clusters { view.removeFromSuperview() }
        // Each segment sits in a shell-owned slot, so a full wing can drop whole segments
        // (farthest from the camera first) without touching the module's own visibility.
        func slots(_ slot: SegmentSlot, only: (SegmentContribution) -> Bool = { _ in true }) -> [SegmentSlotView] {
            segments.items.filter { $0.slot == slot && only($0) }.map { item in
                let container = SegmentSlotView()
                container.owner = segments.owner(of: item.id)
                container.segmentID = item.id
                if item.destination != nil, let label = item.destinationLabel {
                    container.activate = { activate(item.id) }
                    container.toolTip = label
                    container.setAccessibilityElement(true)
                    container.setAccessibilityRole(.button)
                    container.setAccessibilityLabel(label)
                }
                container.identifier = NSUserInterfaceItemIdentifier("segment-slot-" + item.id)
                if keys { container.installKey(item.makeView()) }
                else { embed(item.makeView(), in: container, inset: 0, fill: true) }
                return container
            }
        }
        let plan = Palette.pictures?.pill ?? .usual
        keys = plan.content == .keys
        room = (CGFloat(plan.start), CGFloat(plan.end))
        if plan.line {
            // One thing at a time: the clock, then the state. The camera and microphone indicators stay behind it.
            let line = StateLine(agents: plan.content == .agents)
            stateLine = line
            func own(_ view: NSView, _ id: String) -> SegmentSlotView {
                let slot = SegmentSlotView()
                slot.segmentID = id
                slot.identifier = NSUserInterfaceItemIdentifier("segment-slot-" + id)
                embed(view, in: slot, inset: 0, fill: true)
                return slot
            }
            leadingSlots = line.leading.enumerated().map { own($1, $0 == 0 ? "line.clock" : "line.first") }
            trailingSlots = line.trailing.enumerated().map { own($1, $0 == 0 ? "line.state" : "line.session-\($0)") }
                + slots(.trailing) { $0.id == "capture" }
        } else {
            stateLine = nil
            leadingSlots = slots(.leading)
            trailingSlots = slots(.trailing)
        }
        leading = row(leadingSlots, spacing: 6)
        trailing = row(trailingSlots, spacing: 6)
        leading.identifier = NSUserInterfaceItemIdentifier("notch-left-wing")
        trailing.identifier = NSUserInterfaceItemIdentifier("notch-right-wing")
        let glyph = symbol("circle.lefthalf.filled", size: 13, weight: .medium, color: Palette.textSecondary)
        pillIdle = row([glyph, line("QNotch", size: 12, weight: .semibold, color: Palette.textSecondary)], spacing: 6)
        pill = NSStackView()
        pill.orientation = .horizontal
        pill.spacing = 8
        for view in clusters {
            view.detachesHiddenViews = true
            view.wantsLayer = true
            view.alphaValue = opacity
        }
    }

    /// `gaugeFrom`: where a ring's arc starts (0 as the peek appears, the old level on an update, nil drawn).
    func buildPeek(_ peek: PeekLine, gaugeFrom: Int? = nil) {
        peekLeft.removeFromSuperview(); peekRight.removeFromSuperview()
        let icon = symbol(peek.symbol, size: 12, weight: .semibold, color: peek.tint)
        let left = line(peek.leading, size: 12, weight: .semibold, color: peek.tint)
        left.widthAnchor.constraint(lessThanOrEqualToConstant: 120).isActive = true
        peekLeft = row([icon, left], spacing: 5)
        if let gauge = peek.gauge {
            var views: [NSView] = []
            if gauge.charging { views.append(symbol("bolt.fill", size: 9, weight: .semibold, color: gauge.color)) }
            views.append(BatteryRing(gauge, from: gaugeFrom))
            peekRight = row(views, spacing: 2)
        } else {
            let right = line(peek.trailing, size: 12, weight: .medium, color: Palette.textPrimary)
            right.widthAnchor.constraint(lessThanOrEqualToConstant: 170).isActive = true
            peekRight = row([right], spacing: 0)
        }
        for view in [peekLeft, peekRight] {
            view.wantsLayer = true
            view.identifier = NSUserInterfaceItemIdentifier(view === peekLeft ? "notch-left-wing" : "notch-right-wing")
        }
        peekLeft.setAccessibilityElement(true)
        peekLeft.setAccessibilityRole(.staticText)
        peekLeft.setAccessibilityLabel("\(peek.leading): \(peek.gauge?.accessibilityLabel ?? peek.trailing)")
    }

    /// The pressable segment at a point in window coordinates.
    func segmentID(at point: NSPoint) -> String? {
        (leadingSlots + trailingSlots).first { slot in
            slot.activate != nil && !slot.isHiddenOrHasHiddenAncestor && slot.subviews.first?.isHidden == false &&
                slot.bounds.contains(slot.convert(point, from: nil))
        }?.segmentID
    }

    private func visibleWidth(_ stack: NSStackView) -> CGFloat {
        stack.arrangedSubviews.contains { !$0.isHidden } ? stack.fittingSize.width : 0
    }

    /// Shows each wing's visible segments while they fit, spilling over to the other wing (WingFit).
    private func fitWings(maxWidth: CGFloat, hidden: Set<String>, keyHeight: CGFloat, combined: CGFloat?) {
        func widths(_ slots: [SegmentSlotView]) -> [(ObjectIdentifier, Double?)] {
            slots.map { slot in
                guard let segment = slot.subviews.first, !segment.isHidden, !hidden.contains(slot.owner ?? "") else { return (ObjectIdentifier(slot), nil) }
                return (ObjectIdentifier(slot), Double(segment.fittingSize.width))
            }
        }
        let shown = WingFit.fit(leading: widths(leadingSlots), trailing: widths(trailingSlots), maxWidth: Double(maxWidth), spacing: 6)
        let all = leadingSlots + trailingSlots
        func slots(_ ids: [ObjectIdentifier]) -> [SegmentSlotView] { ids.compactMap { id in all.first { ObjectIdentifier($0) == id } } }
        var left = slots(shown.leading), right = slots(shown.trailing)
        func used(_ slots: [SegmentSlotView]) -> CGFloat {
            slots.reduce(CGFloat.zero) { $0 + ($1.subviews.first?.fittingSize.width ?? 0) }
                + CGFloat(max(0, slots.count - 1)) * 3
        }
        // On a virtual or floating pill the wings share one limit. Frame padding must fit
        // inside that limit too, after both groups of native controls and the middle gap.
        var maxPadding: CGFloat = 6
        if let combined {
            if used(left) + used(right) > combined {
                let smaller = WingFit.fit(leading: widths(leadingSlots), trailing: widths(trailingSlots),
                                          maxWidth: max(0, (combined - 8) / 2), spacing: 6)
                left = slots(smaller.leading)
                right = slots(smaller.trailing)
            }
            let remaining = max(0, combined - used(left) - used(right))
            pill.spacing = min(8, remaining)
            let gap = left.isEmpty || right.isEmpty ? 0 : pill.spacing
            maxPadding = min(maxPadding, floor((remaining - gap) / (2 * CGFloat(max(1, left.count + right.count)))))
        } else if keys { pill.spacing = 8 }
        // Hidden slots stay in their own wing; spilled ones sit at the other wing's outer end.
        let leftOrder = left.filter { !leadingSlots.contains($0) } + leadingSlots.filter { !right.contains($0) }
        let rightOrder = trailingSlots.filter { !left.contains($0) } + right.filter { !trailingSlots.contains($0) }
        for (stack, order, visible) in [(leading, leftOrder, left), (trailing, rightOrder, right)] {
            if keys {
                let count = CGFloat(visible.count)
                stack.spacing = keyHeight > 0 ? 3 : 6
                let padding = min(maxPadding, floor((maxWidth - used(visible)) / (2 * max(1, count))))
                for slot in visible { slot.fitKey(padding: padding, height: keyHeight) }
            }
            if !stack.arrangedSubviews.elementsEqual(order, by: ===) {
                stack.arrangedSubviews.forEach { stack.removeArrangedSubview($0); $0.removeFromSuperview() }
                order.forEach(stack.addArrangedSubview)
            }
            for slot in order { slot.isHidden = !visible.contains(slot) }
        }
    }

    /// The width of each wing beside the camera (or of the floating pill's content) on `layout`, fitting
    /// the segments to it. `hidden`: module owners whose segments do not show.
    func measure(_ layout: DisplayLayout?, hidden: Set<String>, peeking: Bool, game: Bool = false) -> CGFloat {
        let integrated = layout?.integratesTopBand == true
        // The wing grows to at most 170 points (content plus 24 of margin); a pill to 300.
        let virtual = integrated && layout?.integratesCameraHousing == false
        // A virtual notch hides no camera, so its two clusters share the pill instead of each
        // being held to half of it: a longer title may use the room a short right side leaves.
        var capacity: CGFloat = virtual ? StatusGutters.virtualClusterLimit : integrated ? 146 : 150
        if integrated, !virtual, let wings = layout?.wings(expanded: false, wing: 170) {
            capacity = min(capacity, max(0, min(wings.left.width, wings.right.width) - StatusGutters.inset * 2))
        }
        let height = integrated ? (layout?.topBandHeight ?? 0) : 32
        var combined: CGFloat?
        if keys, !game, !peeking {
            let roomWidth = room.start + room.end
            if virtual, let wings = layout?.wings(expanded: false, wing: StatusGutters.virtualWingLimit + ceil(roomWidth / 2)) {
                combined = max(0, wings.left.width + wings.right.width - roomWidth - 2 * StatusGutters.inset)
            } else if !integrated { combined = 300 }
        }
        stateLine?.fit(capacity)
        fitWings(maxWidth: capacity, hidden: hidden, keyHeight: game ? 0 : height, combined: combined)
        let left = peeking ? peekLeft.fittingSize.width : visibleWidth(leading)
        let right = peeking ? peekRight.fittingSize.width : visibleWidth(trailing)
        guard left > 0 || right > 0 else { return 0 }
        if virtual {
            return min(peeking ? 180 : StatusGutters.virtualWingLimit, StatusGutters.virtualWing(left: left, right: right, spacing: 8))
                + ceil((room.start + room.end) / 2)
        }
        if layout?.integratesTopBand == true {
            // Symmetric wings; rounded so a one-character change does not resize the notch. A picture theme's room widens
            // each wing at its outer end, so its parts stand beside the content and never over the camera.
            let roomy = max(left + room.start, right + room.end)
            return min((peeking ? 200 : 170) + max(room.start, room.end), ceil((roomy + 24) / 8) * 8)
        }
        return min(300, left + right + (left > 0 && right > 0 ? 8 : 0)) + room.start + room.end
    }

    /// Places status content. With a physical or virtual housing it sits in the side wings (also while expanded,
    /// so nothing jumps); a floating pill shows it centered and hides it under the open panel.
    func place(on surface: NotchSurfaceView, layout: DisplayLayout, wing: CGFloat, expanded: Bool, peeking: Bool) {
        let active = wing > 0
        // Beside a camera housing the wings stand on the black strip, whatever the style's background is.
        let strip = layout.integratesCameraHousing ? Palette.onStrip : nil
        for stack in [leading, trailing, peekLeft, peekRight] where stack.appearance !== strip { stack.appearance = strip }
        if let wings = layout.wings(expanded: false, wing: wing) {
            pill.isHidden = true
            peekLeft.isHidden = !peeking; peekRight.isHidden = !peeking
            // Beside a camera each cluster keeps to its wing; a virtual notch has no housing to
            // clear, so both clusters span the whole pill and meet in the middle with a small gap.
            let whole = layout.integratesCameraHousing ? nil : wings.left.union(wings.right)
            // A picture theme's room stays free at the outer ends; a peek has the same room.
            let left: CGRect, right: CGRect
            if let whole {
                left = CGRect(x: whole.minX + room.start, y: whole.minY, width: max(0, whole.width - room.start - room.end), height: whole.height)
                right = left
            } else {
                left = CGRect(x: wings.left.minX + room.start, y: wings.left.minY, width: max(0, wings.left.width - room.start), height: wings.left.height)
                right = CGRect(x: wings.right.minX, y: wings.right.minY, width: max(0, wings.right.width - room.end), height: wings.right.height)
            }
            for (stack, area, side) in [(leading, left, StatusGutters.Side.left), (trailing, right, .right),
                                        (peekLeft, left, .left), (peekRight, right, .right)] {
                if stack === leading || stack === trailing { stack.isHidden = !active || peeking }
                guard !stack.isHidden else { continue }
                guard let frame = StatusGutters.frame(size: stack.fittingSize, in: area, side: side) else {
                    stack.isHidden = true
                    continue
                }
                surface.place(stack, at: frame)
            }
        } else {
            if pill.arrangedSubviews.isEmpty { [pillIdle, leading, trailing].forEach(pill.addArrangedSubview) }
            if peeking, peekLeft.superview !== pill { [peekLeft, peekRight].forEach(pill.addArrangedSubview) }
            peekLeft.isHidden = !peeking; peekRight.isHidden = !peeking
            pillIdle.isHidden = active
            leading.isHidden = !active || peeking || visibleWidth(leading) == 0
            trailing.isHidden = !active || peeking || visibleWidth(trailing) == 0
            pill.isHidden = expanded
            let rect = layout.surface(expanded: false, wing: wing)
            let size = pill.fittingSize
            let middle = rect.minX + room.start + (rect.width - room.start - room.end) / 2
            surface.place(pill, at: CGRect(x: middle - size.width / 2, y: rect.midY - size.height / 2, width: size.width, height: size.height))
        }
    }
}
