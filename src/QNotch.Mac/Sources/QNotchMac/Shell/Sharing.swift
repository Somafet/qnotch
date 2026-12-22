import AppKit
import QNotchMacCore

extension Registry where T == ShareRoute {
    func addTargets(to menu: NSMenu, tooLong: Bool = false, send: @escaping (ShareTarget) -> Void) {
        let targets = items.flatMap { $0.targets() }
        guard !targets.isEmpty else { return }
        let destination: NSMenu
        if targets.count > 1 {
            let item = NSMenuItem(title: L.t("devices.send-to-menu"), action: nil, keyEquivalent: "")
            destination = NSMenu()
            item.submenu = destination
            menu.addItem(item)
        } else { destination = menu }
        destination.autoenablesItems = false
        for (index, target) in targets.enumerated() {
            let title = targets.count == 1 ? L.t("devices.send-to", target.name) : target.name
            let item = ClosureMenuItem(title: title) { send(target) }
            item.identifier = NSUserInterfaceItemIdentifier("devices-send-\(index)")
            item.isEnabled = !target.busy && !tooLong
            if tooLong { item.toolTip = L.t("devices.too-long") }
            destination.addItem(item)
        }
    }
}

final class TransferStrip: NSView {
    private let status: TransferStatus
    private let message = line("", size: 12, color: Palette.textPrimary)
    private let bar = NSProgressIndicator()
    private let cancel: NSButton

    init(_ status: TransferStatus, settings: Bool = false) {
        self.status = status
        cancel = actionButton(L.t("taildrop.cancel")) { [weak status] in status?.current?.cancel?() }
        super.init(frame: .zero)
        identifier = NSUserInterfaceItemIdentifier("devices-transfer")
        setAccessibilityElement(true)
        setAccessibilityRole(.group)
        setAccessibilityIdentifier("devices-transfer")
        cancel.identifier = NSUserInterfaceItemIdentifier("devices-transfer-cancel")
        if settings { message.textColor = .labelColor }
        message.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        cancel.setContentHuggingPriority(.required, for: .horizontal)
        bar.setContentHuggingPriority(.init(1), for: .horizontal)
        bar.isIndeterminate = false; bar.maxValue = 1; bar.controlSize = .small
        let body = column([message, bar], spacing: 4)
        bar.widthAnchor.constraint(equalTo: body.widthAnchor).isActive = true
        let stack = row([body, cancel])
        embed(stack, in: self, inset: 0, fill: true)
        body.setContentHuggingPriority(.init(1), for: .horizontal)
        stack.distribution = .fill
        status.observe(self)
        refresh()
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
    override func viewDidMoveToWindow() { super.viewDidMoveToWindow(); refresh() }

    func refresh() {
        let transfer = status.current
        isHidden = transfer == nil
        message.stringValue = transfer?.message ?? ""
        message.toolTip = transfer?.message
        setAccessibilityLabel(transfer?.message)
        cancel.isHidden = transfer?.cancel == nil
        bar.isHidden = transfer?.progress == nil
        bar.doubleValue = transfer?.progress ?? 0
    }
}
