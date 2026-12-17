import AppKit
import QNotchMacCore
import Darwin

struct DevicesSettings: Codable {
    var id = UUID().uuidString.lowercased()
    var enabled = false
    var port = 45874
    var peers: [DevicePeer] = []
}

final class DevicesModule: NotchModule {
    private var context: ModuleContext!
    private var settings = DevicesSettings()
    private var node: DeviceNode?
    private var status = ""
    private var invitation = ""
    private var received: [(String, URL)] = []
    private var operation: Task<Void, Never>?
    private let views = NSHashTable<DevicesSettingsView>.weakObjects()
    private var stopped = false
    private var draftText = ""
    private var draftVersion = 0
    private var sync: DeviceSyncRuntime!
    func initialize(_ context: ModuleContext) {
        self.context = context
        context.registries.dropSources.register(DropSource(id: "devices", title: L.t("devices.module.title"), glyph: "desktopcomputer", order: 30) { [weak self] files in
            guard let self, self.settings.enabled, let node = self.node, node.port > 0 else { return [] }
            return Self.dropTargets(node.devices, busy: self.operation != nil, files: files) { [weak self] id, urls in
                guard let self, self.operation == nil, !urls.isEmpty, !urls.contains(where: \.hasDirectoryPath) else { return }
                self.context.shell?.openSettings(section: "devices")
                Task { @MainActor in self.sendFiles(id, urls) }
            }
        })
        context.registries.shareRoutes.register(ShareRoute(id: "devices", order: 10) { [weak self] text in
            guard let self else { return }
            self.draftText = text; self.draftVersion += 1
            context.shell?.openSettings(section: "devices")
            self.update(L.t("devices.draft"))
        })
        if !Runtime.diagnostics { settings = context.settings.load("devices", default: DevicesSettings()) }
        sync = DeviceSyncRuntime(context: context, deviceID: settings.id, peers: { [weak self] in self?.settings.peers ?? [] }, node: { [weak self] in self?.node })
        sync.changed = { [weak self] in self?.refresh() }
        context.registries.settingsSections.register(ViewContribution(id: "devices", title: L.t("devices.module.title"), order: 35, symbol: "laptopcomputer.and.iphone", tint: .systemBlue) { [weak self] in
            guard let self else { return NSView() }
            let view = DevicesSettingsView(module: self); self.views.add(view); return view
        })
        if !Runtime.diagnostics, settings.enabled { Task { @MainActor [weak self] in await self?.start() } }
    }
    static func dropTargets(_ peers: [DevicePeer], busy: Bool, files: [URL], send: @escaping (String, [URL]) -> Void) -> [DropTarget] {
        let reason: String? = files.contains(where: \.hasDirectoryPath) ? L.t("taildrop.folders-cant-be-sent")
            : busy ? L.t("taildrop.busy-sending") : nil
        return peers.map { peer in
            DropTarget(id: peer.id, title: peer.name, subtitle: reason, glyph: "desktopcomputer",
                       enabled: reason == nil) { send(peer.id, $0) }
        }
    }
    @MainActor private func sendFiles(_ id: String, _ urls: [URL]) {
        run(success: L.t("devices.sent")) { [weak self] node in
            for url in urls {
                try Task.checkCancellation()
                try await node.send(id, file: url) { [weak self] percent in
                    self?.progress(L.t("devices.sending", url.lastPathComponent, percent))
                }
            }
        }
    }
    func setVisibility(panel: Bool, activeTab: String) {}
    func systemDidWake() { sync.configure() }
    func stop() { stopped = true; operation?.cancel(); node?.stop(); node = nil; sync.stop() }
    private func save() { if !Runtime.diagnostics { context.settings.save("devices", settings) } }
    private func update(_ text: String) { status = text; refresh() }
    private func progress(_ text: String) { status = text; for view in views.allObjects { view.updateProgress(text) } }
    private func refresh() { for view in views.allObjects { view.reload() } }
    private func credentials<T>(_ action: @escaping () -> T) async -> T {
        await withCheckedContinuation { continuation in DispatchQueue.global(qos: .utility).async { continuation.resume(returning: action()) } }
    }
    @MainActor private func start() async {
        guard !Runtime.diagnostics, !stopped, node == nil else { return }
        let inbox = FileManager.default.urls(for: .downloadsDirectory, in: .userDomainMask).first!
            .appendingPathComponent("QNotch/Devices", isDirectory: true)
        let fresh = DeviceNode(id: settings.id, name: String((Host.current().localizedName ?? "Mac").prefix(80)), inbox: inbox)
        node = fresh
        for peer in settings.peers {
            let value = await credentials { Keychain.read("QNotch/Devices/" + peer.id) }
            guard node === fresh, !stopped else { fresh.stop(); return }
            if let value, let key = Data(base64Encoded: value) { fresh.restore(peer, key: key) }
        }
        fresh.approve = { peer in
            let alert = NSAlert(); alert.messageText = L.t("devices.add")
            alert.informativeText = L.t("devices.approve", peer.name, peer.host)
            alert.addButton(withTitle: L.t("devices.add")); alert.addButton(withTitle: L.t("taildrop.cancel"))
            return alert.runModal() == .alertFirstButtonReturn
        }
        fresh.persist = { [weak self, weak fresh] peer, key in
            guard let self, let fresh, self.node === fresh, !self.stopped else { return false }
            let saved = await self.credentials { Keychain.write(key.base64EncodedString(), service: "QNotch/Devices/" + peer.id) }
            guard saved, self.node === fresh, !self.stopped else { return false }
            self.settings.peers.removeAll { $0.id == peer.id }; self.settings.peers.append(peer)
            return self.context.settings.save("devices", self.settings)
        }
        fresh.changed = { [weak self] in self?.invitation = ""; self?.sync.configure(); self?.refresh() }
        fresh.exchange = { [weak sync] id, input in guard let sync else { throw DeviceError.unavailable }; return try await sync.exchange(id, input: input) }
        fresh.received = { [weak self] name, path, _ in
            guard let self else { return }
            self.received.insert((name, path), at: 0); self.received = Array(self.received.prefix(20))
            self.update(L.t("devices.received", name))
        }
        fresh.incomingProgress = { [weak self] name, count, total in self?.progress(L.t("devices.receiving", name, count * 100 / max(1, total))) }
        fresh.incomingFailed = { [weak self] name in self?.update(L.t("devices.interrupted", name)) }
        do {
            try await fresh.start(port: settings.port)
            guard node === fresh, !stopped else { fresh.stop(); return }
            settings.enabled = true; save(); update("")
            sync.configure()
        } catch {
            guard node === fresh else { return }
            fresh.stop(); node = nil; settings.enabled = false; save()
            update(L.t("devices.start-error"))
        }
    }
    @MainActor fileprivate func enable(_ on: Bool) {
        guard !Runtime.diagnostics else { return }
        if on { Task { await start() } }
        else { operation?.cancel(); node?.stop(); node = nil; invitation = ""; settings.enabled = false; save(); update("") }
    }
    @MainActor fileprivate func run(success: String, _ work: @escaping (DeviceNode) async throws -> Void) {
        guard let node, operation == nil, !Runtime.diagnostics else { return }
        operation = Task { @MainActor [weak self] in
            guard let self else { return }
            self.update(L.t("devices.connecting"))
            do { try await work(node); self.update(success) }
            catch { self.update(Task.isCancelled ? L.t("devices.cancelled") : L.t("devices.failure")) }
            self.operation = nil; self.refresh()
        }
        refresh()
    }
    fileprivate static func addresses() -> [String] {
        var first: UnsafeMutablePointer<ifaddrs>?
        guard getifaddrs(&first) == 0 else { return [] }
        defer { freeifaddrs(first) }
        var cursor = first, values: [String] = []
        while let entry = cursor {
            defer { cursor = entry.pointee.ifa_next }
            guard let address = entry.pointee.ifa_addr, address.pointee.sa_family == UInt8(AF_INET) else { continue }
            var host = [CChar](repeating: 0, count: Int(NI_MAXHOST))
            if getnameinfo(address, socklen_t(address.pointee.sa_len), &host, socklen_t(host.count), nil, 0, NI_NUMERICHOST) == 0 {
                let value = String(cString: host)
                if DeviceWire.localAddress(value), !value.hasPrefix("127."), !values.contains(value) { values.append(value) }
            }
        }
        return values.isEmpty ? ["127.0.0.1"] : values
    }

    final class DevicesSettingsView: NSView {
        private weak var module: DevicesModule?
        private let status = label("")
        private let invite = NSTextField()
        private let code = NSTextField()
        private let text = NSTextField()
        private let peers = NSPopUpButton()
        private let addresses = NSPopUpButton()
        private let port = NSTextField()
        private let received = column([])
        private var shownDraft = -1
        private var noteSyncSwitch: ActionSwitch?
        private var clipboardSyncSwitch: ActionSwitch?
        private var cancelButton: NSButton?
        private let syncStatus = label("")
        private let conflicts = column([])
        private var sharingSwitch: ActionSwitch?
        private let pairing = column([])
        private let paired = column([])
        private var permissionSwitch: ActionSwitch?
        private var buttons: [NSButton] = []
        init(module: DevicesModule) {
            self.module = module
            super.init(frame: .zero)
            let width = SettingsController.contentWidth
            let enabled = ActionSwitch(L.t("devices.sharing"), value: module.settings.enabled) { [weak module] on in Task { @MainActor in module?.enable(on) } }
            sharingSwitch = enabled; enabled.isEnabled = !Runtime.diagnostics
            addresses.addItems(withTitles: Runtime.diagnostics ? ["192.168.1.10"] : DevicesModule.addresses())
            addresses.setAccessibilityLabel(L.t("devices.address"))
            port.stringValue = String(module.settings.port); port.setAccessibilityLabel(L.t("devices.port")); size(port, width: 72)
            let applyPort = actionButton(L.t("devices.apply")) { [weak self] in
                guard let self, let module = self.module, module.node == nil, let value = Int(self.port.stringValue), (1...65535).contains(value) else { return }
                module.settings.port = value; module.save()
            }
            invite.isEditable = false; invite.isSelectable = true; invite.setAccessibilityLabel(L.t("devices.invitation"))
            code.placeholderString = L.t("devices.paste"); code.setAccessibilityLabel(L.t("devices.incoming"))
            text.placeholderString = L.t("devices.text"); text.setAccessibilityLabel(L.t("devices.text"))
            peers.target = self; peers.action = #selector(selectPeer)
            peers.setAccessibilityLabel(L.t("devices.peers"))
            let noteSync = ActionSwitch(L.t("devices.notes"), value: false) { [weak self] on in self?.setSync(notes: on) }
            let clipboardSync = ActionSwitch(L.t("devices.clipboard"), value: false) { [weak self] on in self?.setSync(clips: on) }
            noteSyncSwitch = noteSync; clipboardSyncSwitch = clipboardSync
            let create = actionButton(L.t("devices.create")) { [weak self] in
                guard let self, let module = self.module else { return }
                do { module.invitation = try module.node?.invite(host: self.addresses.titleOfSelectedItem ?? "").code ?? ""
                    module.update(L.t("devices.expiry"))
                } catch { module.update(L.t("devices.invalid-address")) }
            }
            let add = actionButton(L.t("devices.add")) { [weak self] in
                guard let self, let module = self.module else { return }
                let value = self.code.stringValue.trimmingCharacters(in: .whitespacesAndNewlines); self.code.stringValue = ""
                Task { @MainActor in module.run(success: L.t("devices.paired")) { try await $0.pair(value) } }
            }
            let check = actionButton(L.t("devices.check")) { [weak self] in
                guard let self, let module = self.module, let peer = self.selected else { return }
                Task { @MainActor in module.run(success: L.t("devices.reachable")) { try await $0.send(peer.id) } }
            }
            let remove = actionButton(L.t("devices.remove")) { [weak self] in
                guard let self, let module = self.module, let peer = self.selected, !Runtime.diagnostics else { return }
                module.node?.remove(peer.id); module.settings.peers.removeAll { $0.id == peer.id }; module.save(); module.sync.configure(); module.update(L.t("devices.removed"))
                Task { await module.credentials { Keychain.delete("QNotch/Devices/" + peer.id) } }
            }
            let permission = ActionSwitch(L.t("devices.receive"), value: false) { [weak self] on in
                guard let self, let module = self.module, let peer = self.selected else { return }
                module.node?.setReceive(peer.id, on)
                if let index = module.settings.peers.firstIndex(where: { $0.id == peer.id }) { module.settings.peers[index].receive = on }
                module.save(); module.sync.configure(); module.refresh()
            }
            let sendText = actionButton(L.t("devices.send-text")) { [weak self] in
                guard let self, let module = self.module, let peer = self.selected else { return }
                let value = self.text.stringValue
                Task { @MainActor in module.run(success: L.t("devices.text-sent")) { try await $0.send(peer.id, text: value) } }
            }
            let sendFile = actionButton(L.t("devices.send-file")) { [weak self] in
                guard let self, let module = self.module, let peer = self.selected else { return }
                let panel = NSOpenPanel(); panel.canChooseDirectories = false; panel.allowsMultipleSelection = false
                guard panel.runModal() == .OK, let url = panel.url else { return }
                Task { @MainActor in module.sendFiles(peer.id, [url]) }
            }
            let cancel = actionButton(L.t("taildrop.cancel")) { [weak module] in module?.operation?.cancel() }
            cancelButton = cancel
            let openInbox = actionButton(L.t("devices.open")) { [weak module] in
                guard let module, !Runtime.diagnostics, let downloads = FileManager.default.urls(for: .downloadsDirectory, in: .userDomainMask).first else { return }
                let inbox = downloads.appendingPathComponent("QNotch/Devices", isDirectory: true)
                do { try FileManager.default.createDirectory(at: inbox, withIntermediateDirectories: true); NSWorkspace.shared.open(inbox) } catch { module.update(L.t("devices.open-error")) }
            }
            permissionSwitch = permission
            buttons = [create, add, check, remove, sendText, sendFile]
            let general = settingsGroup([
                    settingsRow(L.t("devices.sharing"), detail: L.t("devices.sharing.hint"), control: enabled, width: width),
                    settingsRow(L.t("devices.port"), detail: L.t("devices.port.hint"), control: row([port, applyPort]), width: width)
            ], width: width)
            pairing.addArrangedSubview(settingsGroup([
                    settingsRow(L.t("devices.address"), detail: L.t("devices.address.hint"), control: addresses, width: width),
                    settingsRow(L.t("devices.another"), detail: L.t("devices.another.hint"), control: create, width: width)
                ], width: width))
            for view in [invite, code, add] as [NSView] { pairing.addArrangedSubview(view) }
            paired.addArrangedSubview(settingsGroup([settingsRow(L.t("devices.peers"), control: peers, width: width),
                               settingsRow(L.t("devices.receive"), control: permission, width: width),
                               settingsRow(L.t("devices.notes"), control: noteSync, width: width),
                               settingsRow(L.t("devices.clipboard"), detail: L.t("devices.clipboard.hint"), control: clipboardSync, width: width)], width: width))
            for view in [syncStatus, conflicts, row([check, remove]), text, row([sendText, sendFile, cancel])] as [NSView] { paired.addArrangedSubview(view) }
            paired.addArrangedSubview(received)
            paired.addArrangedSubview(openInbox)
            let list = column([general, pairing, status, paired])
            for field in [invite, code, text] { field.widthAnchor.constraint(equalToConstant: width).isActive = true }
            status.preferredMaxLayoutWidth = width
            syncStatus.preferredMaxLayoutWidth = width
            embed(list, in: self, inset: 0, fill: true); reload()
        }
        required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
        @objc private func selectPeer() { reload() }
        func updateProgress(_ text: String) { status.stringValue = text }
        private var selected: DevicePeer? {
            guard let module else { return nil }
            let list = module.node?.devices ?? module.settings.peers
            return list.indices.contains(peers.indexOfSelectedItem) ? list[peers.indexOfSelectedItem] : nil
        }
        private func setSync(notes: Bool? = nil, clips: Bool? = nil) {
            guard let module, let peer = selected, !Runtime.diagnostics,
                  let index = module.settings.peers.firstIndex(where: { $0.id == peer.id }) else { return }
            if let notes { module.settings.peers[index].syncNotes = notes }
            if let clips { module.settings.peers[index].syncClipboard = clips }
            let policy = module.settings.peers[index]
            module.node?.setSync(peer.id, notes: policy.syncNotes, clipboard: policy.syncClipboard)
            module.save(); module.sync.configure(); module.refresh()
        }
        func reload() {
            guard let module else { return }
            cancelButton?.isEnabled = module.operation != nil
            if shownDraft != module.draftVersion { text.stringValue = module.draftText; shownDraft = module.draftVersion }
            sharingSwitch?.state = (module.node?.port ?? 0) > 0 ? .on : .off
            let selectedID = selected?.id
            status.stringValue = module.status; invite.stringValue = module.invitation
            let list = module.node?.devices ?? module.settings.peers
            peers.removeAllItems()
            for peer in list { peers.menu?.addItem(withTitle: peer.name, action: nil, keyEquivalent: "") }
            if !list.isEmpty { peers.selectItem(at: 0) }
            if let index = list.firstIndex(where: { $0.id == selectedID }) { peers.selectItem(at: index) }
            let policy = module.settings.peers.first { $0.id == selected?.id }
            noteSyncSwitch?.state = policy?.syncNotes == true ? .on : .off
            clipboardSyncSwitch?.state = policy?.syncClipboard == true ? .on : .off
            permissionSwitch?.state = policy?.receive == true ? .on : .off
            permissionSwitch?.isEnabled = policy != nil && !Runtime.diagnostics
            let sources = module.context.registries.sharedText.items
            noteSyncSwitch?.isEnabled = policy?.receive == true && sources.contains { $0.id == "note" }
            clipboardSyncSwitch?.isEnabled = policy?.receive == true && sources.contains { $0.id == "clipboard" }
            syncStatus.stringValue = module.sync.status
            conflicts.arrangedSubviews.forEach { conflicts.removeArrangedSubview($0); $0.removeFromSuperview() }
            for (index, revision) in module.sync.conflicts.enumerated() {
                let editor = NSTextView()
                editor.isEditable = false; editor.isSelectable = true; editor.isRichText = false; editor.drawsBackground = false
                editor.string = revision.text.isEmpty ? L.t("devices.empty") : revision.text
                editor.font = .systemFont(ofSize: 12); editor.textColor = .labelColor
                editor.isVerticallyResizable = true; editor.autoresizingMask = .width; editor.textContainer?.widthTracksTextView = true
                editor.setAccessibilityLabel(L.t("devices.conflict-version", index + 1))
                let scroll = NSScrollView(); scroll.documentView = editor; scroll.hasVerticalScroller = true
                size(scroll, width: SettingsController.contentWidth, height: 80)
                let choose = actionButton(L.t("devices.use", index + 1)) { [weak module] in module?.sync.resolve(revision.id) }
                conflicts.addArrangedSubview(column([scroll, choose]))
            }
            let ready = (module.node?.port ?? 0) > 0 && module.operation == nil && !Runtime.diagnostics
            for (index, button) in buttons.enumerated() { button.isEnabled = ready && (index < 2 || selected != nil) }
            let active = (module.node?.port ?? 0) > 0 && module.settings.enabled
            pairing.isHidden = !active
            paired.isHidden = !active || policy == nil
            invite.isHidden = module.invitation.isEmpty
            status.isHidden = !active && module.status.isEmpty
            port.isEnabled = module.node == nil && !Runtime.diagnostics
            received.arrangedSubviews.forEach { received.removeArrangedSubview($0); $0.removeFromSuperview() }
            for (name, path) in module.received {
                let show = actionButton(L.t("devices.show")) { NSWorkspace.shared.activateFileViewerSelecting([path]) }
                received.addArrangedSubview(row([label(name + ": " + path.lastPathComponent, size: 11), show]))
            }
        }
    }
}
