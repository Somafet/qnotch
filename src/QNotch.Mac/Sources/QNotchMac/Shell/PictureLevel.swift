import AppKit
import QNotchMacCore

/// A wave and a clipped group of bubbles under the notch mask. Core Animation repeats
/// steady motion. Only a disturbance or level change needs a short integration timer.
final class PictureLevel {
    let fill = CAShapeLayer()
    let edge = CAShapeLayer()
    weak var mask: CAShapeLayer?
    private let lanes = CALayer()
    private let water = CAShapeLayer()
    private(set) var bubbles: [PictureBubble] = []
    private var rect = CGRect.zero
    private var pillHeight: CGFloat = 0, panelHeight: CGFloat = 0
    private var reading: PillLevel?
    private var expanded = false
    private var timer: Timer?
    private let clock: () -> TimeInterval
    private var start: (time: TimeInterval, fraction: CGFloat)?
    private var disturbed: TimeInterval?
    private var lastMove: TimeInterval?
    private var velocity: CGFloat = 0
    private var tiltSpeed: CGFloat = 0
    private var ripple: CGFloat = 0, rippleSpeed: CGFloat = 0
    private var previous: TimeInterval?
    private(set) var fraction: CGFloat = 0
    private(set) var tilt: CGFloat = 0
    var isResponding: Bool { timer != nil }
    var isMoving: Bool { isResponding || fill.animation(forKey: "path") != nil }
    private var canMove: Bool { visible && !lowPower && Motion.moves }
    var lowPower = ProcessInfo.processInfo.isLowPowerModeEnabled {
        didSet { if oldValue != lowPower { refreshMotion() } }
    }
    var visible = true { didSet { if oldValue != visible { refreshMotion() } } }

    init(_ colors: PictureTheme.Level, scale: CGFloat, clock: @escaping () -> TimeInterval = CACurrentMediaTime) {
        self.clock = clock
        fill.fillColor = Palette.color(colors.fill).cgColor
        edge.fillColor = nil
        edge.strokeColor = Palette.color(colors.edge).cgColor
        edge.lineWidth = 1.25
        fill.contentsScale = scale
        edge.contentsScale = scale
        water.contentsScale = scale
        lanes.mask = water
        lanes.masksToBounds = true
        fill.addSublayer(lanes)
        fill.addSublayer(edge)
    }

    deinit { timer?.invalidate() }

    func set(_ value: PillLevel?) {
        guard reading != value else { return }
        let old = reading
        reading = value
        // A change of CPU quarter adds or removes slots without restarting the wave or
        // any existing rise. During a transition the next step already updates the slots.
        if let old, let value, old.fraction == value.fraction {
            guard !isResponding, fraction > 0, !rect.isEmpty else { return }
            let count = expanded ? value.bubbles : min(2, value.bubbles)
            let previousCount = bubbles.count
            guard count != previousCount else { return }
            CATransaction.begin()
            CATransaction.setDisableActions(true)
            CATransaction.setCompletionBlock(nil)
            resizeBubbles(count)
            let time = canMove ? clock() : nil
            let cycle = time == nil ? nil : PoolCycle(expanded: expanded)
            for bubble in bubbles.dropFirst(previousCount) {
                bubble.place(width: rect.width, depth: fraction * rect.height, open: expanded ? 1 : 0, time: time, cycle: cycle)
            }
            CATransaction.commit()
            return
        }
        let now = clock()
        if let value, let old, value.fraction != old.fraction, !rect.isEmpty, canMove {
            // Retarget from the last displayed level, even mid-transition.
            start = (now, fraction)
            rippleSpeed = min(22, rippleSpeed + 12)
            disturbed = now
        } else if old == nil || value == nil { settle() }
        step()
    }

    func move(to rect: CGRect, expanded: Bool = false, from displayed: CGRect? = nil) {
        // An interrupted spring can finish with the same destination but a different displayed
        // mask. Always resolve geometry, even if no new motion needs to be started.
        guard self.rect != rect || expanded != self.expanded else {
            if isResponding || displayed != nil || !canMove && isMoving { step(from: displayed) }
            return
        }
        let now = clock()
        if !self.rect.isEmpty, reading != nil, canMove {
            let dx = rect.midX - self.rect.midX
            if dx != 0 {
                let elapsed = max(1.0 / 120, min(0.06, now - (lastMove ?? now)))
                accelerate(to: dx / elapsed)
                lastMove = now
            }
            if dx != 0 || self.expanded != expanded || self.rect.height != rect.height {
                if self.expanded != expanded || dx != 0 || disturbed == nil {
                    rippleSpeed = min(24, rippleSpeed + (self.expanded != expanded ? 20 : 4))
                }
                disturbed = now
            }
        }
        if expanded { panelHeight = rect.height } else { pillHeight = rect.height }
        self.rect = rect
        self.expanded = expanded
        step(from: displayed)
    }

    /// The free surface tilts away from a lateral acceleration, then rebounds on release.
    private func accelerate(to speed: CGFloat) {
        let next = min(1600, max(-1600, speed))
        tiltSpeed = min(24, max(-24, tiltSpeed - (next - velocity) * 0.016))
        velocity = next
    }

    private func settle() {
        timer?.invalidate()
        timer = nil
        previous = nil
        disturbed = nil
        lastMove = nil
        start = nil
        velocity = 0
        tilt = 0
        tiltSpeed = 0
        ripple = 0
        rippleSpeed = 0
        fraction = reading?.fraction ?? 0
    }

    func refreshMotion() {
        settle()
        step()
    }

    func step(from displayed: CGRect? = nil) {
        guard let reading, !rect.isEmpty, canMove else {
            settle()
            draw()
            return
        }
        let now = clock()
        if let start {
            let progress = min(1, max(0, (now - start.time) / 0.42))
            let ease = progress * progress * (3 - 2 * progress)
            fraction = start.fraction + (reading.fraction - start.fraction) * ease
            if progress == 1 { self.start = nil }
        }
        if let lastMove, now - lastMove > 0.06 { accelerate(to: 0); self.lastMove = nil }
        // Analytic damped oscillator so a slow frame can't increase the energy of the wave.
        let dt = max(0, now - (previous ?? now))
        previous = now
        let decay = exp(-4.5 * dt), sine = sin(12 * dt), cosine = cos(12 * dt)
        let a = tilt, b = (tiltSpeed + 4.5 * a) / 12
        tilt = decay * (a * cosine + b * sine)
        tiltSpeed = 12 * decay * (b * cosine - a * sine) - 4.5 * tilt
        let age = disturbed.map { now - $0 } ?? 2
        let active = age < 1.6 || start != nil
        guard start != nil || (fraction > 0 && active) else {
            settle()
            draw(time: now, cycle: fraction > 0 ? PoolCycle(expanded: expanded) : nil)
            return
        }
        let speed = (rippleSpeed + 3 * ripple) / 8
        let previousRipple = ripple
        ripple = exp(-3 * dt) * (previousRipple * cos(8 * dt) + speed * sin(8 * dt))
        rippleSpeed = 8 * exp(-3 * dt) * (speed * cos(8 * dt) - previousRipple * sin(8 * dt)) - 3 * ripple
        if timer == nil {
            let tick = Timer(timeInterval: 1.0 / 30, repeats: true) { [weak self] _ in self?.step() }
            RunLoop.main.add(tick, forMode: .common)
            timer = tick
        }
        draw(time: now, from: displayed)
    }

    /// The tilt, curved meniscus and whole sine periods all integrate to zero. Scale the
    /// entire deviation near empty/full instead of clipping the crests.
    static func heights(depth: CGFloat, height: CGFloat, tilt: CGFloat, phase: CGFloat, wave: CGFloat, impulse: CGFloat = 0) -> [CGFloat] {
        let force = min(1, max(-1, tilt)) * min(24, height * 0.2)
        let ripple = min(2.5, height * 0.032) * impulse
        let curve = min(2, height * 0.05)
        let amplitude = abs(force) + abs(wave) + abs(ripple) * 1.35 + curve
        let scale = min(1, min(depth, height - depth) / max(0.001, amplitude))
        return (0...64).map { index in
            let x = CGFloat(index) / 64
            let angle = 2 * CGFloat.pi * x
            let travel = sin(angle - phase)
            let offset = force * (2 * x - 1) + curve * cos(angle) + wave * travel
                + ripple * (travel + 0.35 * sin(2 * angle - phase * 1.7))
            return depth + scale * offset
        }
    }

    private func draw(time: Double? = nil, cycle: PoolCycle? = nil, from displayed: CGRect? = nil) {
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        // Repeating animations must never hold up a surrounding panel transition's completion.
        CATransaction.setCompletionBlock(nil)
        defer { CATransaction.commit() }
        for layer in [fill, edge, water] { layer.removeAnimation(forKey: "path") }
        guard let reading, fraction > 0, !rect.isEmpty else {
            fill.path = nil
            edge.path = nil
            water.path = nil
            resizeBubbles(0)
            return
        }
        let follow = isResponding && mask?.animation(forKey: "morph") != nil
        let area = follow ? (displayed ?? mask?.presentation()?.path?.boundingBoxOfPath ?? rect) : rect
        var open: CGFloat = expanded ? 1 : 0
        if follow, panelHeight > pillHeight {
            open = min(1, max(0, (area.height - pillHeight) / (panelHeight - pillHeight)))
        }
        let depth = area.height * fraction
        let wave = time == nil ? 0 : 1.2 + 2.3 * open
        let count = cycle?.frames ?? 1
        let phase = (time ?? 0) * (2 * .pi / PoolCycle.period)
        resizeBubbles(open > 0 ? reading.bubbles : min(2, reading.bubbles))
        lanes.frame = area
        // Use the same path for the mask, shifted below the meniscus by half its stroke.
        water.frame = lanes.bounds
        water.bounds.origin = CGPoint(x: area.minX, y: area.minY + edge.lineWidth / 2)
        var pools = [CGPath](), surfaces = [CGPath]()
        for step in 0..<count {
            let at = phase + 2 * CGFloat.pi * CGFloat(step) / CGFloat(count)
            let heights = Self.heights(depth: depth, height: area.height, tilt: tilt, phase: at, wave: wave, impulse: ripple)
            let surface = CGMutablePath()
            surface.move(to: CGPoint(x: area.minX, y: area.minY + heights[0]))
            for i in 1..<heights.count {
                let x = area.minX + CGFloat(i) / CGFloat(heights.count - 1) * area.width
                surface.addLine(to: CGPoint(x: x, y: area.minY + heights[i]))
            }
            let pool = surface.mutableCopy()!
            pool.addLine(to: CGPoint(x: area.maxX, y: area.minY))
            pool.addLine(to: CGPoint(x: area.minX, y: area.minY))
            pool.closeSubpath()
            pools.append(pool)
            surfaces.append(surface)
        }
        fill.path = pools.first
        water.path = pools.first
        edge.path = surfaces.first
        cycle?.animate(fill, "path", pools)
        cycle?.animate(water, "path", pools)
        cycle?.animate(edge, "path", surfaces)
        for bubble in bubbles {
            bubble.place(width: area.width, depth: depth, open: open, time: time, cycle: cycle)
        }
    }

    private func resizeBubbles(_ count: Int) {
        while bubbles.count > count {
            let bubble = bubbles.removeLast()
            bubble.stop()
            bubble.lane.removeFromSuperlayer()
        }
        while bubbles.count < count {
            let bubble = PictureBubble(index: bubbles.count, scale: edge.contentsScale)
            lanes.addSublayer(bubble.lane)
            bubbles.append(bubble)
        }
    }
}
