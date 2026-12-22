import AppKit
import QNotchMacCore

final class DevicesSettingsView: NSView {
    private weak var module: DevicesModule?
    private let width = SettingsController.contentWidth
    private let list = column([], spacing: 16)
    private let address = NSTextField()
    private var manual = false
    private var advanced = false

    init(module: DevicesModule) {
        self.module = module
        super.init(frame: .zero)
        size(self, width: width)
        embed(list, in: self, inset: 0, fill: true)
        address.identifier = NSUserInterfaceItemIdentifier("devices-address")
        address.placeholderString = L.t("devices.peer-address")
        address.setAccessibilityLabel(L.t("devices.peer-address"))
        address.onAction { [weak self] in self?.pairAddress() }
        size(address, width: 310)
        module.view = self
        reload()
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    override func viewWillMove(toWindow newWindow: NSWindow?) {
        if let window {
            NotificationCenter.default.removeObserver(self, name: NSWindow.willCloseNotification, object: window)
            leave()
        }
        super.viewWillMove(toWindow: newWindow)
    }

    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        guard let window, let module else { return }
        module.view = self
        NotificationCenter.default.addObserver(self, selector: #selector(leave), name: NSWindow.willCloseNotification, object: window)
        module.checkAll()
    }

    @objc private func leave() {
        guard let module, module.view === self else { return }
        module.view = nil
        module.done()
    }

    private func button(_ title: String, _ id: String, accent: Bool = false, action: @escaping () -> Void) -> NSButton {
        let control: NSButton = accent ? HoverButton(title, style: .accent, action: action) : actionButton(title, size: .regular, action)
        control.identifier = NSUserInterfaceItemIdentifier(id)
        return control
    }

    private func trailing(_ controls: [NSView]) -> NSView {
        let stack = row([spacer()] + controls)
        size(stack, width: width)
        return stack
    }

    private func note(_ text: String) -> NSTextField {
        let view = label(text, color: .secondaryLabelColor)
        view.preferredMaxLayoutWidth = width
        return view
    }

    func reload() {
        guard let module else { return }
        let editing = address.currentEditor() != nil
        list.arrangedSubviews.forEach { $0.removeFromSuperview() }
        let title = module.comparison.map { L.t("devices.pair-with", $0.name) } ?? (module.adding ? L.t("devices.add") : L.t("devices.module.title"))
        let heading = label(title, size: 22, weight: .bold)
        heading.preferredMaxLayoutWidth = width
        list.addArrangedSubview(heading)
        if let comparison = module.comparison {
            showCode(module, name: comparison.name, code: comparison.code)
            return
        }
        if module.fileTab == nil {
            let strip = TransferStrip(module.context.registries.transfers, settings: true)
            size(strip, width: width)
            list.addArrangedSubview(strip)
        }
        if !module.status.isEmpty { list.addArrangedSubview(note(module.status)) }
        if module.adding {
            showNearby(module)
            if editing && address.window != nil { window?.makeFirstResponder(address) }
        } else {
            manual = false; address.stringValue = ""
            showDevices(module)
        }
    }

    private func addButton(_ module: DevicesModule) -> NSButton {
        button(L.t("devices.add"), "devices-add", accent: module.peers.isEmpty) { [weak module] in module?.add() }
    }

    private func showDevices(_ module: DevicesModule) {
        if module.peers.isEmpty {
            list.addArrangedSubview(note(L.t("devices.intro")))
        } else {
            let toggle = ActionSwitch(L.t("devices.sharing"), value: module.active) { [weak module] in module?.sharing($0) }
            toggle.identifier = NSUserInterfaceItemIdentifier("devices-sharing")
            list.addArrangedSubview(settingsGroup([settingsRow(L.t("devices.sharing"), detail: L.t("devices.sharing.hint"), control: toggle, width: width)], width: width))
            for (index, peer) in module.peers.enumerated() { showPeer(module, peer, index) }
            showSync(module)
            let open = button(L.t("devices.open"), "devices-folder") { [weak module] in module?.openFolder() }
            list.addArrangedSubview(settingsGroup([settingsRow(L.t("devices.inbox"), detail: L.t("devices.inbox.hint"), control: open, width: width)], width: width))
        }
        list.addArrangedSubview(trailing([addButton(module)]))
        let disclosure = actionButton("", size: .regular, bezel: .disclosure) { [weak self] in
            self?.advanced.toggle(); self?.reload()
        }
        disclosure.setButtonType(.pushOnPushOff)
        disclosure.state = advanced ? .on : .off
        disclosure.setAccessibilityLabel(L.t("devices.advanced"))
        list.addArrangedSubview(row([disclosure, label(L.t("devices.advanced"), weight: .medium)], spacing: 5))
        if advanced { showPort(module) }
    }

    private func showPeer(_ module: DevicesModule, _ peer: DevicePeer, _ index: Int) {
        let title = module.title(peer)
        let more = NSButton(image: NSImage(systemSymbolName: "ellipsis.circle", accessibilityDescription: nil)!, target: nil, action: nil)
        more.isBordered = false
        more.identifier = NSUserInterfaceItemIdentifier("devices-more-\(index)")
        more.setAccessibilityLabel(L.t("devices.more", title))
        more.toolTip = L.t("devices.more", title)
        more.onAction { [weak more, weak module] in
            guard let more, let module else { return }
            let menu = NSMenu()
            menu.autoenablesItems = false
            let check = ClosureMenuItem(title: L.t("devices.check")) { module.check(peer) }
            check.identifier = NSUserInterfaceItemIdentifier("devices-check")
            check.isEnabled = module.active
            let remove = ClosureMenuItem(title: L.t("devices.remove")) { module.remove(peer) }
            remove.identifier = NSUserInterfaceItemIdentifier("devices-remove")
            menu.addItem(check); menu.addItem(remove)
            menu.popUp(positioning: nil, at: NSPoint(x: 0, y: more.bounds.minY), in: more)
        }
        let state = module.active ? module.checks[peer.id] ?? L.t("devices.status.checking") : L.t("devices.status.off")
        var rows = [settingsRow(title, detail: state, control: more, width: width)]
        func toggle(_ text: String, _ detail: String?, _ id: String, _ key: WritableKeyPath<DevicePeer, Bool>) {
            let control = ActionSwitch(text, value: peer[keyPath: key]) { [weak module] in module?.change(peer, key: key, to: $0) }
            control.identifier = NSUserInterfaceItemIdentifier("devices-\(id)-\(index)")
            rows.append(settingsRow(text, detail: detail, control: control, width: width))
        }
        toggle(L.t("devices.receive"), nil, "receive", \.receive)
        let sources = module.context.registries.sharedText.items
        if peer.receive && sources.contains(where: { $0.id == "note" }) {
            toggle(L.t("devices.notes"), L.t("devices.notes.hint"), "notes", \.syncNotes)
        }
        if peer.receive && sources.contains(where: { $0.id == "clipboard" }) {
            toggle(L.t("devices.clipboard"), L.t("devices.clipboard.hint"), "clipboard", \.syncClipboard)
        }
        list.addArrangedSubview(settingsGroup(rows, width: width))
    }

    private func showSync(_ module: DevicesModule) {
        guard module.sync.notesOn || module.sync.clipsOn else { return }
        list.addArrangedSubview(note(module.sync.status))
        guard module.sync.notesOn else { return }
        for (index, revision) in module.sync.conflicts.enumerated() {
            let editor = NSTextView()
            editor.isEditable = false; editor.isSelectable = true; editor.isRichText = false; editor.drawsBackground = false
            editor.string = revision.text.isEmpty ? L.t("devices.empty") : revision.text
            editor.font = .systemFont(ofSize: 12); editor.textColor = .labelColor
            editor.isVerticallyResizable = true; editor.autoresizingMask = .width; editor.textContainer?.widthTracksTextView = true
            editor.setAccessibilityLabel(L.t("devices.conflict-version", index + 1))
            let scroll = NSScrollView(); scroll.documentView = editor; scroll.hasVerticalScroller = true
            size(scroll, width: width, height: 80)
            let choose = actionButton(L.t("devices.use", index + 1)) { [weak module] in module?.sync.resolve(revision.id) }
            list.addArrangedSubview(column([scroll, trailing([choose])]))
        }
    }

    private func showPort(_ module: DevicesModule) {
        let port = NSTextField(string: String(module.settings.port))
        port.identifier = NSUserInterfaceItemIdentifier("devices-port")
        port.setAccessibilityLabel(L.t("devices.port"))
        size(port, width: 72)
        let apply = actionButton(L.t("devices.apply")) { [weak module, weak port] in
            guard let field = port, let value = Int(field.stringValue), (1...65535).contains(value) else { NSSound.beep(); return }
            module?.applyPort(value)
        }
        port.isEnabled = !module.active; apply.isEnabled = port.isEnabled
        let hint = module.active ? L.t("devices.port.locked") : L.t("devices.port.hint")
        list.addArrangedSubview(settingsGroup([settingsRow(L.t("devices.port"), detail: hint, control: row([port, apply]), width: width)], width: width))
    }

    private func showNearby(_ module: DevicesModule) {
        list.addArrangedSubview(note(L.t("devices.add.hint")))
        let hosts = Runtime.diagnostics ? ["192.168.1.10"] : DevicesModule.addresses()
        let full = module.peers.count >= 20
        if !module.active && module.node == nil {
            showPort(module)
            list.addArrangedSubview(trailing([addButton(module)]))
        } else if hosts.isEmpty {
            list.addArrangedSubview(note(L.t("devices.no-network")))
        } else {
            if module.denied { list.addArrangedSubview(note(L.t("devices.permission"))) }
            if full { list.addArrangedSubview(note(L.t("devices.full"))) }
            var rows: [NSView] = []
            for peer in module.nearby {
                let paired = module.peers.contains { $0.id == peer.id }
                if full && !paired { continue }
                let pair = button(paired ? L.t("devices.pair-again") : L.t("devices.pair"), "devices-pair-\(rows.count)") { [weak module] in module?.pair(peer) }
                pair.isEnabled = module.active && module.connecting == nil
                let hint = paired ? L.t("devices.found.paired") : L.t("devices.found.new")
                rows.append(settingsRow(peer.name, detail: module.connecting?.id == peer.id ? L.t("devices.connecting") : hint, control: pair, width: width))
            }
            if !rows.isEmpty { list.addArrangedSubview(settingsGroup(rows, width: width)) }
            else if !module.denied && !full { list.addArrangedSubview(note(L.t("devices.looking"))) }
            if !full {
                if manual {
                    let pair = button(L.t("devices.pair"), "devices-address-pair") { [weak self] in self?.pairAddress() }
                    pair.isEnabled = module.active && module.connecting == nil
                    address.isEnabled = pair.isEnabled
                    let addresses = hosts.map { module.settings.port == 45874 ? $0 : $0 + ":\(module.settings.port)" }
                    list.addArrangedSubview(note(L.t("devices.peer-address.hint", addresses.joined(separator: ", "))))
                    list.addArrangedSubview(trailing([address, pair]))
                    if module.connecting?.id == "" { list.addArrangedSubview(note(L.t("devices.connecting"))) }
                } else {
                    let link = HoverButton(L.t("devices.enter-address"), style: .link) { [weak self] in
                        guard let self else { return }
                        self.manual = true; self.reload(); self.window?.makeFirstResponder(self.address)
                    }
                    link.identifier = NSUserInterfaceItemIdentifier("devices-address-show")
                    list.addArrangedSubview(trailing([link]))
                }
            }
        }
        let done = button(L.t("devices.done"), "devices-done") { [weak module] in module?.done() }
        list.addArrangedSubview(trailing([done]))
    }

    private func pairAddress() {
        guard address.isEnabled else { return }
        module?.pair(DeviceWire.address(address.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)))
    }

    private func showCode(_ module: DevicesModule, name: String, code: String) {
        window?.makeFirstResponder(nil)
        let digits = line(String(code.prefix(3)) + " " + code.suffix(3), size: 44, weight: .semibold)
        digits.font = .monospacedDigitSystemFont(ofSize: 44, weight: .semibold)
        digits.identifier = NSUserInterfaceItemIdentifier("devices-code")
        digits.setAccessibilityLabel(L.t("devices.code"))
        digits.setAccessibilityValue(code.map(String.init).joined(separator: " "))
        let question = note(module.waiting ? L.t("devices.code.waiting", name) : L.t("devices.code.question", name))
        let cancel = button(L.t("taildrop.cancel"), "devices-code-cancel") { [weak module] in module?.cancel() }
        let match = button(L.t("devices.match"), "devices-match", accent: true) { [weak module] in module?.confirm() }
        match.isEnabled = !module.waiting
        let group = column([digits, question], spacing: 10, alignment: .centerX)
        size(group, width: width)
        list.addArrangedSubview(group)
        list.addArrangedSubview(trailing([cancel, match]))
        window?.defaultButtonCell = nil
    }
}
