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
    private(set) var context: ModuleContext!
    private(set) var settings = DevicesSettings()
    private(set) var node: DeviceNode?
    private(set) var sync: DeviceSyncRuntime!
    private(set) var adding = false
    private(set) var nearby: [DevicePeer] = []
    private(set) var connecting: DevicePeer?
    private(set) var comparison: (name: String, code: String)?
    private(set) var waiting = false
    private(set) var denied = false
    private(set) var status = ""
    private(set) var checks: [String: String] = [:]
    private var operation: Task<Void, Never>?
    private var sendingFiles = false
    private var sleepObserver: NSObjectProtocol?
    private var stopped = false
    private let attempts = DeviceNode.Attempts()
    private var staged: DevicePeer?
    weak var view: DevicesSettingsView?
    var peers: [DevicePeer] { settings.peers.sorted(by: DevicePeer.ordered) }
    var active: Bool { settings.enabled && (Runtime.diagnostics || (node?.port ?? 0) > 0) }
    var fileTab: String? {
        guard let id = context.registries.fileInboxes.items.first?.id, context.shell?.tabVisible(id) == true else { return nil }
        return id
    }
    private let inbox: URL
    private let discovery: DeviceDiscovery
    private enum KeyAccess { case reading, refused }
    private var keyAccess: [String: KeyAccess] = [:]
    private let readKey: (String) -> Keychain.Lookup
    init(discovery: DeviceDiscovery = BonjourDiscovery(), inbox: URL? = nil,
         readKey: @escaping (String) -> Keychain.Lookup = { Keychain.lookup($0) }) {
        self.readKey = readKey
        self.discovery = discovery
        self.inbox = inbox ?? FileManager.default.urls(for: .downloadsDirectory, in: .userDomainMask)[0].appendingPathComponent("QNotch/Devices", isDirectory: true)
    }

    func initialize(_ context: ModuleContext) {
        self.context = context
        if Runtime.diagnostics {
            settings.enabled = true
            settings.peers = [Self.studio]
            checks[Self.studio.id] = L.t("devices.status.reachable")
        } else {
            settings = context.settings.load("devices", default: DevicesSettings())
            if settings.peers.isEmpty { settings.enabled = false }
            sleepObserver = NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.willSleepNotification, object: nil, queue: .main) { [weak self] _ in
                self?.done()
            }
        }
        sync = DeviceSyncRuntime(context: context, deviceID: settings.id, peers: { [weak self] in self?.peers ?? [] }, node: { [weak self] in self?.node })
        sync.changed = { [weak self] in if self?.adding == false { self?.view?.reload() } }
        context.registries.settingsSections.register(ViewContribution(id: "devices", title: L.t("devices.module.title"), order: 35, symbol: "desktopcomputer", tint: .systemBlue, suppliesHeading: true) { [weak self] in
            guard let self else { return NSView() }
            return DevicesSettingsView(module: self)
        })
        context.registries.dropSources.register(DropSource(id: "devices", title: L.t("devices.module.title"), glyph: "desktopcomputer", order: 30) { [weak self] files in
            guard let self, self.active else { return [] }
            return Self.dropTargets(self.peers, busy: self.operation != nil, files: files) { [weak self] id, urls in
                guard let self, let peer = self.peers.first(where: { $0.id == id }) else { return }
                if let tab = self.fileTab { self.context.shell?.selectTab(tab) }
                self.sendFiles(peer, urls)
            }
        })
        context.registries.shareRoutes.register(ShareRoute(id: "devices", order: 10) { [weak self] in
            guard let self, self.active else { return [] }
            return self.peers.map { peer in
                ShareTarget(name: self.title(peer), busy: self.operation != nil, sendFile: { [weak self] in self?.sendFiles(peer, [$0]) },
                            sendText: { [weak self] in self?.sendText(peer, $0, completion: $1) })
            }
        })
        if settings.enabled && !Runtime.diagnostics { start() }
    }

    func title(_ peer: DevicePeer) -> String {
        peers.contains { $0.name == peer.name && $0.id != peer.id } ? peer.name + " (" + peer.address + ")" : peer.name
    }

    static func dropTargets(_ peers: [DevicePeer], busy: Bool, files: [URL], send: @escaping (String, [URL]) -> Void) -> [DropTarget] {
        let reason: String? = files.contains(where: \.hasDirectoryPath) ? L.t("taildrop.folders-cant-be-sent")
            : busy ? L.t("taildrop.busy-sending") : nil
        return peers.map { peer in
            DropTarget(id: peer.id, title: peer.name, subtitle: reason, glyph: "desktopcomputer",
                       enabled: reason == nil) { send(peer.id, $0) }
        }
    }
    static func addresses() -> [String] {
        DeviceNetwork.hints(DeviceNetwork.interfaces().map(\.host))
    }

    func setVisibility(panel: Bool, activeTab: String) {}
    func systemDidWake() { sync.configure() }
    func stop() {
        stopped = true
        if let sleepObserver { NSWorkspace.shared.notificationCenter.removeObserver(sleepObserver) }
        operation?.cancel(); node?.stop(); node = nil
        if staged != nil { _ = finish(false) }
        context.registries.transfers.current = nil
        sync.stop()
    }

    private func save() { if !Runtime.diagnostics { context.settings.save("devices", settings) } }
    func setup(_ text: String) { status = text; view?.reload() }
    private func credentials<T>(_ action: @escaping () -> T) async -> T {
        await withCheckedContinuation { continuation in DispatchQueue.global(qos: .utility).async { continuation.resume(returning: action()) } }
    }

    private func currentPeer(_ peer: DevicePeer, on node: DeviceNode) -> DevicePeer? {
        guard self.node === node else { return nil }
        return settings.peers.first { $0.id == peer.id && $0.credential == peer.credential }
    }

    @MainActor private func restoreKey(_ peer: DevicePeer, on node: DeviceNode) async {
        guard currentPeer(peer, on: node) != nil else { return }
        keyAccess[peer.credential] = .reading
        let result = await credentials { [readKey] in readKey("QNotch/Devices/" + peer.credential) }
        guard let current = currentPeer(peer, on: node) else { return }
        keyAccess[peer.credential] = result == .refused ? .refused : nil
        if case let .value(value) = result, let key = Data(base64Encoded: value) {
            node.restore(current, key: key)
        }
    }

    private func deleteCredential(_ peer: DevicePeer) {
        keyAccess[peer.credential] = nil
        DispatchQueue.global(qos: .utility).async { Keychain.delete("QNotch/Devices/" + peer.credential) }
    }

    // Stage under a fresh Keychain account. The old settings and key remain usable until both sides say saved.
    @MainActor private func stage(_ peer: DevicePeer, key: Data, on fresh: DeviceNode) async -> Bool {
        let written = await credentials { Keychain.write(key.base64EncodedString(), service: "QNotch/Devices/" + peer.credential) }
        guard written else { return false }
        var candidate = settings
        candidate.peers.removeAll { $0.id == peer.id }
        candidate.peers.append(peer)
        guard node === fresh, adding, context.settings.save("devices-pending", candidate) else { deleteCredential(peer); return false }
        staged = peer
        return true
    }

    private func finish(_ commit: Bool) -> Bool {
        guard let staged else { return false }
        self.staged = nil
        let pending = context.settings.directory.appendingPathComponent("devices-pending.json")
        let destination = context.settings.directory.appendingPathComponent("devices.json")
        if commit, rename(pending.path, destination.path) == 0 {
            if let old = peers.first(where: { $0.id == staged.id }) { deleteCredential(old) }
            settings.peers.removeAll { $0.id == staged.id }
            settings.peers.append(staged)
            return true
        } else {
            try? FileManager.default.removeItem(at: pending)
            deleteCredential(staged)
            return false
        }
    }

    private func start() {
        guard !Runtime.diagnostics, !stopped else { return }
        if let node { if node.port > 0 { node.addMode(adding) }; return }
        let name = DeviceWire.displayName(Host.current().localizedName ?? "Mac")
        let fresh = DeviceNode(id: settings.id, name: name.isEmpty ? "Mac" : name, inbox: inbox, discovery: discovery, attempts: attempts)
        node = fresh
        fresh.persist = { [weak self, weak fresh] peer, key in
            guard let self, let fresh else { return false }
            return await self.stage(peer, key: key, on: fresh)
        }
        fresh.finishSave = { [weak self] in self?.finish($0) ?? false }
        fresh.found = { [weak self] nearby, denied in
            guard let self, self.adding else { return }
            self.nearby = nearby; self.denied = denied
            if self.comparison == nil { self.view?.reload() }
        }
        fresh.showingCode = { [weak self] peer, code in
            self?.comparison = (peer.name, code)
            self?.setup("")
        }
        fresh.pairFailed = { [weak self] failure, name in
            guard let self else { return }
            self.resetPairing()
            switch failure {
            case .unreachable: self.setup(L.t("devices.pair-unreachable", name))
            case .cancelled: self.setup("")
            case .remoteCancel: self.setup(L.t("devices.pair-cancelled-by", name))
            case .stopped: self.setup(L.t("devices.pair-stopped"))
            case .save: self.setup(L.t("devices.pair-save-error"))
            }
        }
        fresh.paired = { [weak self] peer in
            guard let self else { return }
            self.done(); self.sync.configure()
            self.setup(L.t("devices.paired", peer.name))
            self.checkAll()
        }
        fresh.exchange = { [weak sync] id, input in guard let sync else { throw DeviceError.unavailable }; return try await sync.exchange(id, input: input) }
        installInboxes(fresh)
        Task { @MainActor in
            for peer in settings.peers { await restoreKey(peer, on: fresh) }
            guard node === fresh else { return }
            do {
                try await fresh.start(port: settings.port)
                guard node === fresh else { fresh.stop(); return }
                settings.enabled = true; save()
                fresh.addMode(adding)
                sync.configure(); setup(""); checkAll()
            } catch {
                guard node === fresh else { return }
                disable()
                setup(L.t("devices.start-error"))
            }
        }
    }

    private func disable() {
        operation?.cancel(); node?.stop(); node = nil
        if staged != nil { _ = finish(false) }
        keyAccess.removeAll()
        settings.enabled = false; save(); checks.removeAll(); sync.configure()
        context.registries.transfers.current = nil
    }

    func sharing(_ on: Bool) {
        Analytics.record("devices", "change", target: "devices_sharing", enabled: on)
        if on { start() } else { disable() }
        setup("")
    }

    func applyPort(_ value: Int) {
        guard node == nil, (1...65535).contains(value) else { return }
        settings.port = value; save()
    }

    func checkAll() {
        guard active && !Runtime.diagnostics, let node else { return }
        let list = peers
        for peer in list { checks[peer.id] = L.t("devices.status.checking") }
        if !adding { view?.reload() }
        Task { @MainActor in
            for peer in list {
                guard self.node === node else { return }
                await ping(peer, on: node)
            }
        }
    }

    func check(_ peer: DevicePeer) {
        guard let node, active, currentPeer(peer, on: node) != nil else { return }
        checks[peer.id] = L.t("devices.status.checking")
        if !adding { view?.reload() }
        Task { @MainActor in await ping(peer, on: node, retryKey: true) }
    }

    @MainActor private func ping(_ peer: DevicePeer, on node: DeviceNode, retryKey: Bool = false) async {
        guard currentPeer(peer, on: node) != nil, keyAccess[peer.credential] != .reading else { return }
        if retryKey && !node.hasKey(peer.id) {
            await restoreKey(peer, on: node)
            guard currentPeer(peer, on: node) != nil else { return }
            if node.hasKey(peer.id) { sync.configure() }
        }
        let status: String
        do {
            try await node.send(peer.id)
            status = L.t("devices.status.reachable")
        } catch DeviceError.pairAgain {
            status = keyAccess[peer.credential] == .refused ? L.t("devices.status.keychain") : L.t("devices.status.pair-again")
        } catch { status = L.t("devices.status.unreachable") }
        guard currentPeer(peer, on: node) != nil else { return }
        checks[peer.id] = status
        if !adding { view?.reload() }
    }

    func remove(_ peer: DevicePeer) {
        Analytics.record("devices", "remove")
        guard !Runtime.diagnostics else { return }
        node?.remove(peer.id); settings.peers.removeAll { $0.id == peer.id }
        if settings.peers.isEmpty { disable() } else { save(); sync.configure() }
        deleteCredential(peer)
        setup(L.t("devices.removed", peer.name))
    }

    func change(_ peer: DevicePeer, key: WritableKeyPath<DevicePeer, Bool>, to value: Bool) {
        let target = key == \.receive ? "devices_receive" : key == \.syncNotes ? "devices_notes" : "devices_clipboard"
        Analytics.record("devices", "change", target: target, enabled: value)
        guard let index = settings.peers.firstIndex(where: { $0.id == peer.id }) else { return }
        settings.peers[index][keyPath: key] = value
        let policy = settings.peers[index]
        node?.setReceive(peer.id, policy.receive)
        node?.setSync(peer.id, notes: policy.syncNotes, clipboard: policy.syncClipboard)
        save(); sync.configure(); view?.reload()
    }

    func openFolder() {
        guard !Runtime.diagnostics else { return }
        do {
            try FileManager.default.createDirectory(at: inbox, withIntermediateDirectories: true)
            if !NSWorkspace.shared.open(inbox) { setup(L.t("devices.folder-error")) }
        } catch { setup(L.t("devices.folder-error")) }
    }

    func add() {
        if !adding { Analytics.record("devices", "add") }
        adding = true
        start()
        setup("")
    }

    func pair(_ peer: DevicePeer?) {
        guard let node, node.adding, connecting == nil, node.pairing == nil else { return }
        guard let peer else { setup(L.t("devices.address-format")); return }
        let again = peers.contains { $0.id == peer.id }
        let target = peer.id.isEmpty ? "devices_address" : (again ? "devices_again" : "devices_nearby")
        Analytics.record("devices", "pair", target: target)
        connecting = peer; setup("")
        Task { @MainActor in
            guard self.adding, self.connecting == peer, node.pairing == nil else { return }
            do { try await node.pair(peer) }
            catch {
                if self.connecting == peer && node.pairing == nil {
                    self.resetPairing()
                    self.setup(L.t("devices.pair-unreachable", peer.name))
                }
            }
        }
    }

    func confirm() {
        Analytics.record("devices", "confirm")
        waiting = true; node?.confirm(); view?.reload()
    }
    func cancel() {
        Analytics.record("devices", "cancel_pair")
        node?.cancelPairing()
    }
    private func resetPairing() { connecting = nil; comparison = nil; waiting = false }
    func done() {
        guard adding else { return }
        adding = false; nearby = []; denied = false; resetPairing()
        node?.addMode(false)
        if peers.isEmpty { disable() }
        setup("")
    }

    private func peek(_ text: String) {
        context.shell?.peek(symbol: "desktopcomputer", tint: .systemBlue, leading: text, trailing: "", seconds: 4)
    }

    private func installInboxes(_ fresh: DeviceNode) {
        fresh.acceptText = { [weak self] name, text in
            guard let self, self.context.registries.textInboxes.items.first?.receive(text, name) == true else { return false }
            self.peek(L.t("devices.text-from", name))
            return true
        }
        fresh.received = { [weak self] name, path in
            guard let self else { return }
            self.context.registries.fileInboxes.items.first?.receive(path, name)
            if !self.sendingFiles { self.context.registries.transfers.current = nil }
            self.peek(L.t("devices.file-from", path.lastPathComponent, name))
        }
        fresh.incomingProgress = { [weak self] name, file, count, total in
            guard let self, !self.sendingFiles else { return }
            self.context.registries.transfers.current = FileTransfer(message: L.t("devices.receiving", file, name), progress: Double(count) / Double(max(1, total)))
        }
        fresh.incomingFailed = { [weak self] name, file in
            guard let self, !self.sendingFiles else { return }
            self.result(L.t("devices.receive-failed", file, name))
        }
    }

    private func result(_ text: String) {
        context.registries.transfers.current = FileTransfer(message: text)
        if fileTab == nil { peek(text) }
    }

    func sendText(_ peer: DevicePeer, _ text: String, completion: @escaping (String) -> Void) {
        Analytics.record("devices", "send_text")
        guard let node, operation == nil else { completion(L.t("devices.text-failed", peer.name)); return }
        operation = Task { @MainActor in
            defer { operation = nil }
            do { try await node.send(peer.id, text: text); completion(L.t("devices.sent-to", peer.name)) }
            catch { completion(L.t("devices.text-failed", peer.name)) }
        }
    }

    func cancelSend() {
        Analytics.record("devices", "cancel_send")
        operation?.cancel()
    }

    func sendFiles(_ peer: DevicePeer, _ urls: [URL]) {
        Analytics.record("devices", "send_files")
        guard let node, operation == nil, !urls.isEmpty, !urls.contains(where: \.hasDirectoryPath) else { return }
        sendingFiles = true
        operation = Task { @MainActor in
            defer { operation = nil; sendingFiles = false }
            for (index, url) in urls.enumerated() {
                let name = url.lastPathComponent
                let message = urls.count == 1 ? L.t("devices.sending", name, peer.name) : L.t("devices.sending-of", name, peer.name, index + 1, urls.count)
                let transfer = FileTransfer(message: message, progress: 0) { [weak self] in self?.cancelSend() }
                do {
                    try Task.checkCancellation()
                    context.registries.transfers.current = transfer
                    try await node.send(peer.id, file: url) { [weak self] percent in
                        self?.context.registries.transfers.current?.progress = Double(percent) / 100
                    }
                } catch {
                    if self.node === node { result(Task.isCancelled ? L.t("devices.cancelled") : L.t("devices.send-failed", name, peer.name)) }
                    return
                }
            }
            result(L.t("devices.sent-to", peer.name))
        }
    }

    private static let studio = DevicePeer(id: "studio", name: "Studio PC", host: "192.168.1.20", port: 45874)
    func demo(code: Bool) {
        guard Runtime.diagnostics else { return }
        adding = true
        nearby = [DevicePeer(id: "office", name: "Office Mac", host: "192.168.1.21", port: 45874), Self.studio]
        comparison = code ? (Self.studio.name, "482913") : nil
        view?.reload()
    }
}
