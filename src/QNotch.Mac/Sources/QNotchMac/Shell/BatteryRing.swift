import AppKit
import QNotchMacCore

/// A peek's gauge in place of its trailing text: a level from 0 to 100, and whether it charges
/// (spec/headphones.md, Battery ring).
struct PeekGauge: Equatable {
    let level: Int
    let charging: Bool

    init(level: Int, charging: Bool) {
        self.level = min(100, max(0, level))
        self.charging = charging
    }

    /// Success at 20 % and above, warning from 10 to 19, danger below 10; success while charging.
    var color: NSColor {
        if charging || level >= 20 { return .systemGreen }
        return level >= 10 ? .systemOrange : .systemRed
    }

    var accessibilityLabel: String {
        let name = L.t("headphones.battery-level", L.t("headphones.level", level))
        return charging ? name + ", " + L.t("headphones.charging") : name
    }
}

/// The ring: a track, an arc from the top running clockwise in proportion to the level, and the
/// number in the middle. As tall as the peek's text line, so the wing never grows.
final class BatteryRing: NSView {
    static let diameter: CGFloat = 17
    private let gauge: PeekGauge
    private let track = CAShapeLayer()
    private let arc = CAShapeLayer()
    private let number: NSTextField

    /// `from`: the level the arc starts from (0 when the peek appears, the old level on an update).
    init(_ gauge: PeekGauge, from: Int?) {
        self.gauge = gauge
        number = NSTextField(labelWithString: "\(gauge.level)")
        super.init(frame: NSRect(x: 0, y: 0, width: Self.diameter, height: Self.diameter))
        wantsLayer = true
        translatesAutoresizingMaskIntoConstraints = false
        widthAnchor.constraint(equalToConstant: Self.diameter).isActive = true
        heightAnchor.constraint(equalToConstant: Self.diameter).isActive = true
        let width: CGFloat = 1.8
        let rect = bounds.insetBy(dx: width / 2, dy: width / 2)
        let path = CGMutablePath()
        // Unflipped layer: clockwise from the top.
        path.addArc(center: CGPoint(x: rect.midX, y: rect.midY), radius: rect.width / 2,
                    startAngle: .pi / 2, endAngle: .pi / 2 - 2 * .pi, clockwise: true)
        for (shape, color) in [(track, gauge.color.withAlphaComponent(0.25)), (arc, gauge.color)] {
            shape.frame = bounds
            shape.path = path
            shape.fillColor = nil
            shape.strokeColor = color.cgColor
            shape.lineWidth = width
            shape.lineCap = .round
            layer?.addSublayer(shape)
        }
        let end = CGFloat(gauge.level) / 100
        arc.strokeEnd = end
        arc.isHidden = gauge.level == 0
        if let from, from != gauge.level, Motion.enabled, !Motion.instant {
            let sweep = CABasicAnimation(keyPath: "strokeEnd")
            sweep.fromValue = CGFloat(from) / 100
            sweep.toValue = end
            // The peek appearing sweeps in 400 ms; a changed level moves in 250.
            sweep.duration = from == 0 ? 0.4 : 0.25
            sweep.timingFunction = Motion.easeOut
            arc.isHidden = false
            arc.add(sweep, forKey: "sweep")
        }
        // Tabular digits, small enough for "100" inside the track.
        number.font = .monospacedDigitSystemFont(ofSize: gauge.level == 100 ? 6 : 7, weight: .semibold)
        number.textColor = Palette.textPrimary
        number.alignment = .center
        number.translatesAutoresizingMaskIntoConstraints = false
        addSubview(number)
        NSLayoutConstraint.activate([number.centerXAnchor.constraint(equalTo: centerXAnchor),
                                     number.centerYAnchor.constraint(equalTo: centerYAnchor)])
        setAccessibilityElement(true)
        setAccessibilityRole(.levelIndicator)
        setAccessibilityLabel(gauge.accessibilityLabel)
        setAccessibilityValue(gauge.level)
        identifier = NSUserInterfaceItemIdentifier("peek-gauge")
    }

    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
}
