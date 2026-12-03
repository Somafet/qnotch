import AppKit
import QNotchMacCore

// MARK: - Home card

/// Up to three headsets, connected first; or a state line with its action at the trailing end.
final class HeadphonesCardView: NSView {
    private weak var module: HeadphonesModule?
    private let stack = column([], spacing: 10)
    private var rendered: [String] = []

    init(module: HeadphonesModule) {
        self.module = module
        super.init(frame: .zero)
        stack.detachesHiddenViews = true
        embed(stack, in: self, inset: 0)
        reload()
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    func reload() {
        guard let module else { return }
        let now = Date()
        let rows = Headphones.rows(module.state.headsets)
        // Rebuilt only when what it shows changes.
        let key = ["\(module.cardState)"] + rows.map { headset in
            [headset.name, "\(headset.connected)", "\(HeadphonesText.cardLine(headset))", HeadphonesText.parts(headset, omitUnknown: false),
             HeadphonesText.level(headset.single), "\(headset.inEarLeft == true)\(headset.inEarRight == true)"].joined(separator: "|")
        }
        guard key != rendered else { return }
        rendered = key
        stack.arrangedSubviews.forEach { $0.removeFromSuperview() }
        switch module.cardState {
        case .needsAccess(let denied):
            stack.addArrangedSubview(caption(L.t("headphones.access-needed"),
                                             action: denied ? L.t("headphones.open-system-settings") : L.t("headphones.allow"),
                                             id: "headphones-allow") { HeadphonesAccess.act() })
        case .bluetoothOff:
            stack.addArrangedSubview(caption(L.t("headphones.bluetooth-off"), action: L.t("headphones.bluetooth-settings"),
                                             id: "headphones-bluetooth-settings") { HeadphonesAccess.openBluetoothSettings() })
        case .nonePaired:
            stack.addArrangedSubview(caption(L.t("headphones.none-paired"), action: L.t("headphones.bluetooth-settings"),
                                             id: "headphones-bluetooth-settings") { HeadphonesAccess.openBluetoothSettings() })
        case .rows:
            for (index, headset) in rows.enumerated() {
                let view = headset.kind == .airpods ? airPodsRow(headset, now: now) : genericRow(headset, now: now)
                view.identifier = NSUserInterfaceItemIdentifier("headphones-device-\(index)")
                stack.addArrangedSubview(view)
                view.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true
            }
        }
        for view in stack.arrangedSubviews { view.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true }
    }

    /// The state text with its action at the trailing end (ui-conventions, caption strip).
    private func caption(_ text: String, action: String, id: String, run: @escaping () -> Void) -> NSView {
        let message = label(text, size: 12, color: Palette.textSecondary)
        message.preferredMaxLayoutWidth = 150
        message.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        let button = HoverButton(action, style: .link, action: run)
        button.identifier = NSUserInterfaceItemIdentifier(id)
        button.setContentCompressionResistancePriority(.required, for: .horizontal)
        let strip = row([message, spacer(), button], spacing: 8)
        strip.alignment = .firstBaseline
        return strip
    }

    private func title(_ headset: Headset) -> NSStackView {
        let glyph = symbol(HeadphonesModule.symbol(for: headset), size: 13, weight: .medium,
                           color: headset.connected ? Palette.textPrimary : Palette.textTertiary)
        size(glyph, width: 18)
        let name = line(headset.name, size: 13, weight: .semibold, color: headset.connected ? Palette.textPrimary : Palette.textSecondary)
        name.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        return row([glyph, name], spacing: 6)
    }

    private func genericRow(_ headset: Headset, now: Date) -> NSView {
        let text = headset.connected ? HeadphonesText.level(headset.single) : L.t("headphones.not-connected")
        let trailing = line(text, size: 12, weight: .medium, color: headset.connected ? Palette.textPrimary : Palette.textTertiary)
        trailing.font = .monospacedDigitSystemFont(ofSize: 12, weight: .medium)
        trailing.setContentCompressionResistancePriority(.defaultHigh, for: .horizontal)
        let view = row([title(headset), spacer(), trailing], spacing: 8)
        return view
    }

    private func airPodsRow(_ headset: Headset, now: Date) -> NSView {
        var detail: [NSView] = []
        switch HeadphonesText.cardLine(headset) {
        case .parts:
            for (index, part) in HeadphonesText.partList(headset, omitUnknown: false).enumerated() {
                if index > 0 { detail.append(small(" · ")) }
                detail.append(small(part.text))
                if part.inEar { detail.append(InEarDot()) }
            }
        case .text(let text):
            detail.append(small(text))
        case .notConnected:
            detail.append(small(L.t("headphones.not-connected"), color: Palette.textTertiary))
        }
        let parts = row(detail, spacing: 0)
        parts.alignment = .centerY
        let indent = NSView()
        size(indent, width: 18)
        return column([title(headset), row([indent, parts], spacing: 6)], spacing: 2)
    }

    private func small(_ text: String, color: NSColor = Palette.textSecondary) -> NSTextField {
        let view = line(text, size: 11, color: color)
        view.font = .monospacedDigitSystemFont(ofSize: 11, weight: .regular)
        return view
    }
}

/// The small dot after a pod's level while it is in an ear.
private final class InEarDot: NSView {
    init() {
        super.init(frame: .zero)
        let dot = FillView(fill: Palette.accent, stroke: nil, radius: 2.5)
        size(dot, width: 5, height: 5)
        embed(dot, in: self, inset: NSEdgeInsets(top: 0, left: 3, bottom: 0, right: 1), fill: true)
        setAccessibilityElement(true)
        setAccessibilityRole(.staticText)
        setAccessibilityLabel(L.t("headphones.in-ear"))
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
}

// MARK: - Settings section

/// Settings, Headphones: the access line while access is missing, then the three switches. The case
/// row shows only while an AirPods is paired, and keeps its value meanwhile.
final class HeadphonesSettingsView: NSView {
    private weak var module: HeadphonesModule?
    private var accessGroup: NSView!
    private var accessText: NSTextField?
    private var accessButton: HoverButton!
    private var caseRow: NSView!

    init(module: HeadphonesModule) {
        self.module = module
        super.init(frame: .zero)
        let width = SettingsController.contentWidth
        let settings = module.settings
        accessButton = HoverButton(L.t("headphones.allow"), style: .link) { HeadphonesAccess.act() }
        accessButton.identifier = NSUserInterfaceItemIdentifier("headphones-allow")
        accessGroup = settingsGroup([settingsRow(L.t("headphones.access-needed"), control: accessButton, width: width)], width: width)
        let connected = ActionSwitch(L.t("headphones.show-connected"), value: settings.showConnected) { [weak module] value in
            Analytics.setting("headphones_show_connected", enabled: value); module?.set { $0.showConnected = value }
        }
        connected.identifier = NSUserInterfaceItemIdentifier("headphones-show-connected")
        let showCase = ActionSwitch(L.t("headphones.show-case"), value: settings.showCase) { [weak module] value in
            Analytics.setting("headphones_show_case", enabled: value); module?.set { $0.showCase = value }
        }
        showCase.identifier = NSUserInterfaceItemIdentifier("headphones-show-case")
        let low = ActionSwitch(L.t("headphones.low-battery"), value: settings.lowBattery) { [weak module] value in
            Analytics.setting("headphones_low_battery", enabled: value); module?.set { $0.lowBattery = value }
        }
        low.identifier = NSUserInterfaceItemIdentifier("headphones-low-battery")
        caseRow = settingsRow(L.t("headphones.show-case"), detail: L.t("headphones.show-case.hint"), control: showCase, width: width)
        let options = settingsGroup([
            settingsRow(L.t("headphones.show-connected"), detail: L.t("headphones.show-connected.hint"), control: connected, width: width),
            caseRow,
            settingsRow(L.t("headphones.low-battery"), detail: L.t("headphones.low-battery.hint"), control: low, width: width)
        ], width: width)
        let stack = column([accessGroup, options], spacing: 20)
        stack.detachesHiddenViews = true
        embed(stack, in: self, inset: 0, fill: true)
        reload()
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    func reload() {
        guard let module else { return }
        accessGroup.isHidden = module.access == .allowed
        accessButton.text = module.access == .denied ? L.t("headphones.open-system-settings") : L.t("headphones.allow")
        accessButton.setAccessibilityLabel(accessButton.text)
        caseRow.isHidden = !module.state.hasAirPods
    }
}
