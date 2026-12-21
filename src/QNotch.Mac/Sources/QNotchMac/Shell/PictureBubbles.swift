import AppKit

/// Discrete steps keep the entire pool on the same cadence, even on high refresh displays.
/// The repeating animations live in the compositor. No callbacks are needed between readings.
struct PoolCycle {
    static let period = 5.6
    let frames: Int
    let rate: Float
    var interval: Double { Self.period / Double(frames) }

    init(expanded: Bool) {
        rate = expanded ? 30 : 12
        frames = Int(Self.period * Double(rate))
    }

    func animate(_ layer: CALayer, _ key: String, _ values: [Any], duration: Double? = nil, offset: Double = 0) {
        let animation = CAKeyframeAnimation(keyPath: key)
        animation.values = values
        animation.calculationMode = .discrete
        animation.duration = duration ?? Double(values.count) * interval
        animation.timeOffset = offset.truncatingRemainder(dividingBy: animation.duration)
        animation.preferredFrameRateRange = CAFrameRateRange(minimum: rate, maximum: rate, preferred: rate)
        animation.repeatCount = .infinity
        layer.add(animation, forKey: key)
    }
}

/// One slot. The lane changes once per period. Inside it, the ring rises once, fades,
/// and waits for the next lane. All tracks use the same clock through level and size changes.
final class PictureBubble {
    let lane = CALayer()
    let ring = CAShapeLayer()
    private let light = CAShapeLayer()
    private let index: Int
    private static let lanes: [CGFloat] = [0.16, 0.64, 0.32, 0.80, 0.48]
    private var radius: CGFloat = 0

    init(index: Int, scale: CGFloat) {
        self.index = index
        ring.contentsScale = scale
        light.contentsScale = scale
        ring.fillColor = CGColor(gray: 1, alpha: 0.08)
        ring.strokeColor = CGColor(gray: 1, alpha: 0.45)
        ring.lineWidth = 1
        light.fillColor = CGColor(gray: 1, alpha: 0.75)
        lane.addSublayer(ring)
        ring.addSublayer(light)
    }

    func stop() {
        lane.removeAllAnimations()
        ring.removeAllAnimations()
    }

    func place(width: CGFloat, depth: CGFloat, open: CGFloat, time: TimeInterval?, cycle: PoolCycle?) {
        stop()
        let panel: CGFloat = [4.0, 3.0, 3.6, 2.6][index]
        let pill: CGFloat = index < 2 ? [2.4, 1.8][index] : panel
        let r = pill + (panel - pill) * open
        if radius != r {
            radius = r
            ring.path = CGPath(ellipseIn: CGRect(x: -r, y: -r, width: 2 * r, height: 2 * r), transform: nil)
            light.path = CGPath(ellipseIn: CGRect(x: -0.65 * r, y: 0.05 * r, width: 0.6 * r, height: 0.6 * r), transform: nil)
        }
        func x(_ n: Int) -> CGFloat {
            let lane = Self.lanes[(n + 2 * index) % Self.lanes.count]
            // Stagger the four slots even when their independent periods pick the same lane.
            return width * (lane + 0.04 * CGFloat(index))
        }
        guard let time else {
            lane.position = CGPoint(x: x(0), y: 0)
            let height: CGFloat = [0.25, 0.55, 0.40, 0.70][index]
            ring.position = CGPoint(x: 0, y: height * depth)
            ring.opacity = 1
            return
        }

        let period = [15.0, 19, 17, 21][index]
        let phase = Double(index) * 0.37
        let elapsed = time + phase * period
        let age = elapsed.truncatingRemainder(dividingBy: period)
        let distance = max(0, depth - 2 + r)
        let speed = max(6 + 10 * open, distance / (period - 3))
        func y(_ t: Double) -> CGFloat { min(distance, t * speed) - r }
        func alpha(_ t: Double) -> CGFloat { min(1, max(0, (distance - t * speed) / 4)) }
        func wobble(_ t: Double) -> CGFloat { (0.8 + 0.7 * open) * sin(.pi * (t + 2 * phase)) }

        lane.position = CGPoint(x: x(Int(elapsed / period)), y: 0)
        ring.position = CGPoint(x: wobble(time), y: y(age))
        ring.opacity = Float(alpha(age))
        guard let cycle else { return }
        // Only five x values are needed for the entire lane sequence. The shorter tracks
        // repeat independently, so the two-second wobble also spans odd-length periods.
        let rate = Double(cycle.rate)
        let frames = 0..<Int(period * rate)
        cycle.animate(lane, "position.x", Self.lanes.indices.map(x), duration: period * Double(Self.lanes.count), offset: elapsed)
        cycle.animate(ring, "position.y", frames.map { y(Double($0) / rate) }, duration: period, offset: elapsed)
        cycle.animate(ring, "opacity", frames.map { alpha(Double($0) / rate) }, duration: period, offset: elapsed)
        cycle.animate(ring, "position.x", (0..<Int(2 * rate)).map { wobble(Double($0) / rate) }, duration: 2, offset: time)
    }
}
