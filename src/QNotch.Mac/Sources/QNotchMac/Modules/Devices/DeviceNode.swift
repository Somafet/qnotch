import Foundation
import Network

/// The module calls synchronous state methods on the main thread; async operations explicitly
/// return to the main actor between socket awaits. Disk work lives in DeviceDisk.
final class DeviceNode {
    final class Attempts {
        private var times: [TimeInterval] = []
        func accept(now: TimeInterval = ProcessInfo.processInfo.systemUptime) -> Bool {
            times.removeAll { now - $0 >= 60 }
            guard times.count < 5 else { return false }
            times.append(now)
            return true
        }
    }

    let id: String
    let name: String
    let inbox: URL
    private(set) var port = 0
    private var listener: NWListener?
    private(set) var adding = false
    private(set) var pairing: DevicePairing?
    private let discovery: DeviceDiscovery?
    var found: ([DevicePeer], Bool) -> Void = { _, _ in }
    var showingCode: (DevicePeer, String) -> Void = { _, _ in }
    var pairFailed: (PairFailure, String) -> Void = { _, _ in }
    var finishSave: (Bool) -> Bool = { _ in true }
    private let attempts: Attempts
    var idleTimeout: TimeInterval = 120
    private var peers: [String: (DevicePeer, Data)] = [:]
    private var sockets: [UUID: DeviceSocket] = [:]
    private var generation = UUID()
    private let disk = DeviceDisk()
    var persist: @MainActor (DevicePeer, Data) async -> Bool = { _, _ in false }
    var paired: (DevicePeer) -> Void = { _ in }
    var acceptText: (String, String) -> Bool = { _, _ in false }
    var received: (String, URL) -> Void = { _, _ in }
    var incomingProgress: (String, String, Int64, Int64) -> Void = { _, _, _, _ in }
    var incomingFailed: (String, String) -> Void = { _, _ in }
    var exchange: (@MainActor (String, Data) async throws -> Data)?
    var devices: [DevicePeer] { peers.values.map(\.0).sorted(by: DevicePeer.ordered) }
    init(id: String, name: String, inbox: URL, discovery: DeviceDiscovery? = nil, attempts: Attempts = Attempts()) {
        self.id = id; self.name = name; self.inbox = inbox; self.discovery = discovery; self.attempts = attempts
    }
    func hasKey(_ id: String) -> Bool { peers[id] != nil }
    func restore(_ peer: DevicePeer, key: Data) { if key.count == 32 { peers[peer.id] = (peer, key) } }
    func remove(_ id: String) { peers[id] = nil; for socket in sockets.values where socket.peerID == id { socket.close() } }
    func setReceive(_ id: String, _ receive: Bool) {
        peers[id]?.0.receive = receive
        if !receive { for socket in sockets.values where socket.peerID == id { socket.close() } }
    }
    func setSync(_ id: String, notes: Bool, clipboard: Bool) { peers[id]?.0.syncNotes = notes; peers[id]?.0.syncClipboard = clipboard }

    @MainActor func start(port requested: Int = 45874) async throws {
        guard let number = UInt16(exactly: requested), let port = NWEndpoint.Port(rawValue: number) else { throw DeviceError.invalid }
        let listener = try NWListener(using: .tcp, on: port)
        self.listener = listener
        let current = generation
        listener.newConnectionHandler = { [weak self] connection in
            Task { @MainActor [weak self] in
                guard let self, self.generation == current, self.sockets.count < 4,
                      case let .hostPort(host, _) = connection.endpoint, DeviceWire.localAddress(String(describing: host)) else { connection.cancel(); return }
                let socket = DeviceSocket(connection, timeout: 10), token = UUID()
                self.sockets[token] = socket
                defer { socket.close(); self.sockets[token] = nil }
                try? await self.serve(socket, host: String(describing: host), generation: current)
            }
        }
        try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Void, Error>) in
            // All listener callbacks are serialized on main; consume this handler exactly once.
            listener.stateUpdateHandler = { [weak self] state in
                switch state {
                case .ready:
                    listener.stateUpdateHandler = nil
                    self?.port = Int(listener.port?.rawValue ?? 0)
                    continuation.resume()
                case .failed(let error): listener.stateUpdateHandler = nil; continuation.resume(throwing: error)
                case .cancelled: listener.stateUpdateHandler = nil; continuation.resume(throwing: DeviceError.unavailable)
                default: break
                }
            }
            listener.start(queue: .main)
        }
    }
    func addMode(_ on: Bool) {
        guard on != adding, let listener else { return }
        adding = on
        if on {
            discovery?.start(listener, id: id, name: name, changed: found)
        } else {
            discovery?.stop()
            cancelPairing()
        }
    }

    func confirm() { pairing?.events.continuation.yield(.confirm) }
    func cancelPairing() {
        guard let pairing else { return }
        pairing.cancelled = true
        if pairing.code == nil { pairing.socket.close() }
        else { pairing.events.continuation.yield(.cancel) }
    }

    @MainActor func pair(_ target: DevicePeer) async throws {
        guard adding, pairing == nil, port > 0, target.id != id, DeviceWire.localAddress(target.host),
              sockets.count < 4, (1...65535).contains(target.port), let port = NWEndpoint.Port(rawValue: UInt16(target.port)) else { throw DeviceError.invalid }
        let socket = DeviceSocket(NWConnection(host: NWEndpoint.Host(target.host), port: port, using: .tcp), timeout: 10)
        let token = UUID()
        sockets[token] = socket
        defer { socket.close(); sockets[token] = nil }
        try await runPairing(DevicePairing(socket, target: target, client: true), request: nil)
    }

    @MainActor private func runPairing(_ attempt: DevicePairing, request: Data?) async throws {
        pairing = attempt
        var staged = false
        do {
            let keys = try await attempt.exchange(id: id, name: name, port: port, request: request)
            guard pairing === attempt, adding, !attempt.cancelled, let peer = attempt.peer,
                  peers.count < 20 || peers[peer.id] != nil else { throw DeviceError.declined }
            attempt.code = keys.code
            showingCode(peer, keys.code)
            try await attempt.confirm(keys) {
                staged = await self.persist(peer, keys.permanent)
                return staged
            }
            guard adding, !attempt.cancelled else { throw PairFailure.cancelled }
            guard finishSave(true) else { throw PairFailure.save }
            remove(peer.id)
            peers[peer.id] = (peer, keys.permanent)
            pairing = nil
            addMode(false)
            paired(peer)
        } catch {
            if staged { _ = finishSave(false) }
            if pairing === attempt {
                pairing = nil
                let failure = error as? PairFailure ?? (attempt.code == nil ? .unreachable : .stopped)
                if adding { pairFailed(attempt.cancelled ? .cancelled : failure, attempt.peer?.name ?? attempt.target.name) }
            }
            throw error
        }
    }

    @MainActor private func serve(_ socket: DeviceSocket, host: String, generation current: UUID) async throws {
        let bytes = try await socket.readPacket(max: 1024)
        let hello = try JSONDecoder().decode(DeviceHello.self, from: bytes)
        guard hello.v == 1, DeviceWire.validID(hello.id), hello.id != id else { throw DeviceError.invalid }
        if hello.pair {
            guard adding else { throw DeviceError.declined }
            let peer = try JSONDecoder().decode(PairPacket.self, from: bytes).peer(host: host, excluding: id)
            guard peers.count < 20 || peers[peer.id] != nil else { throw DeviceError.declined }
            if let pairing {
                let target = pairing.target
                guard pairing.client, pairing.code == nil, id > peer.id,
                      target.id.isEmpty ? (target.host == host && target.port == peer.port) : target.id == peer.id else { throw DeviceError.declined }
                cancelPairing()
            }
            guard attempts.accept() else { throw DeviceError.declined }
            try await runPairing(DevicePairing(socket, target: peer, client: false), request: bytes)
            return
        }
        guard hello.nonce?.count == 32, let secret = peers[hello.id]?.1 else { throw DeviceError.declined }
        socket.peerID = hello.id
        let challenge = DeviceWire.randomKey()
        try await socket.write(challenge)
        let channel = DeviceChannel(socket: socket, key: DeviceWire.connectionKey(secret: secret, challenge: challenge, hello: bytes), challenge: challenge, client: false, idleTimeout: idleTimeout)
        let request = try JSONDecoder().decode(DeviceMessage.self, from: await channel.read())
        guard current == generation, let trusted = peers[hello.id], trusted.1 == secret, trusted.0.receive else { try await channel.send(DeviceReply(ok: false, error: "Receiving from this device is off.")); return }
        if request.op == "ping" { try await channel.send(DeviceReply(ok: true)); return }
        if request.op == "sync" {
            guard let exchange, let count = request.size, count > 0, count <= DeviceWire.maxSync else {
                try await channel.send(DeviceReply(ok: false, error: "Synchronization is unavailable.")); return
            }
            try await channel.send(DeviceReply(ok: true))
            let input = try await channel.readBytes(count)
            guard current == generation, peers[hello.id]?.0.receive == true else { throw DeviceError.declined }
            let output = try await exchange(hello.id, input)
            guard !output.isEmpty, output.count <= DeviceWire.maxSync else { throw DeviceError.invalid }
            try await channel.send(DeviceReply(ok: true, size: Int64(output.count))); try await channel.sendBytes(output); return
        }
        if request.op == "text", let text = request.text, text.utf16.count <= 16000 {
            if acceptText(trusted.0.name, text) { try await channel.send(DeviceReply(ok: true)); return }
            let path = inbox.appendingPathComponent(UUID().uuidString.lowercased() + "-text.txt")
            do { try await disk.saveText(text, at: path) }
            catch { incomingFailed(trusted.0.name, path.lastPathComponent); throw error }
            received(trusted.0.name, path); try await channel.send(DeviceReply(ok: true)); return
        }
        guard request.op == "file", let name = request.name, let length = request.size, (0...DeviceWire.maxFile).contains(length) else { throw DeviceError.invalid }
        try DeviceWire.validateName(name)
        let target = inbox.appendingPathComponent(name)
        let part = inbox.appendingPathComponent(UUID().uuidString).appendingPathExtension("part")
        let file: FileHandle
        do { file = try await disk.prepare(part) }
        catch { incomingFailed(trusted.0.name, name); throw error }
        do {
            incomingProgress(trusted.0.name, name, 0, length)
            var progressAt = ProcessInfo.processInfo.systemUptime
            try await channel.send(DeviceReply(ok: true))
            var count: Int64 = 0
            while count < length {
                let data = try await channel.read()
                guard !data.isEmpty, data.count <= length - count, current == generation, peers[hello.id] != nil else { throw DeviceError.invalid }
                try await disk.append(data, to: file); count += Int64(data.count)
                if ProcessInfo.processInfo.systemUptime - progressAt >= 0.25 {
                    progressAt = ProcessInfo.processInfo.systemUptime; incomingProgress(trusted.0.name, name, count, length)
                }
            }
            guard current == generation, peers[hello.id]?.0.receive == true else { throw DeviceError.declined }
            let destination = try await disk.finish(file, part: part, target: target)
            received(trusted.0.name, destination); try await channel.send(DeviceReply(ok: true))
        } catch { incomingFailed(trusted.0.name, name); await disk.discard(file, part: part); throw error }
    }
    @MainActor private func use(_ peer: DevicePeer, key: Data, action: (DeviceChannel) async throws -> Void) async throws {
        guard port > 0, sockets.count < 4, DeviceWire.localAddress(peer.host), (1...65535).contains(peer.port), let port = NWEndpoint.Port(rawValue: UInt16(peer.port)) else { throw DeviceError.unavailable }
        let socket = DeviceSocket(NWConnection(host: NWEndpoint.Host(peer.host), port: port, using: .tcp), timeout: 10), token = UUID()
        socket.peerID = peer.id
        sockets[token] = socket
        defer { socket.close(); sockets[token] = nil }
        try await withTaskCancellationHandler {
            let bytes = try JSONEncoder().encode(DeviceHello(v: 1, id: id, pair: false, nonce: DeviceWire.randomKey()))
            try await socket.writePacket(bytes)
            let challenge = try await socket.readChallenge()
            socket.setDeadline(after: idleTimeout)
            try await action(DeviceChannel(socket: socket, key: DeviceWire.connectionKey(secret: key, challenge: challenge, hello: bytes), challenge: challenge, client: true, idleTimeout: idleTimeout))
        } onCancel: { socket.connection.cancel() }
    }
    @MainActor func send(_ id: String, text: String? = nil, file: URL? = nil, progress: @escaping (Int) -> Void = { _ in }) async throws {
        guard let trusted = peers[id] else { throw DeviceError.pairAgain }
        try await use(trusted.0, key: trusted.1) { channel in
            guard let file else {
                if let text, text.utf16.count > 16000 { throw DeviceError.invalid }
                try await channel.send(DeviceMessage(op: text == nil ? "ping" : "text", text: text))
                if text == nil { _ = try await channel.reply() } else { try await channel.checkReply() }
                return
            }
            try DeviceWire.validateName(file.lastPathComponent)
            let (handle, length) = try await disk.open(file)
            do {
                guard (0...DeviceWire.maxFile).contains(length) else { throw DeviceError.invalid }
                try await channel.send(DeviceMessage(op: "file", name: file.lastPathComponent, size: length)); try await channel.checkReply()
                var sent: Int64 = 0, progressAt = ProcessInfo.processInfo.systemUptime
                while sent < length {
                    let bytes = try await disk.read(handle, count: Int(min(Int64(DeviceWire.chunk), length - sent)))
                    guard !bytes.isEmpty else { throw DeviceError.invalid }
                    try await channel.send(bytes); sent += Int64(bytes.count)
                    if ProcessInfo.processInfo.systemUptime - progressAt >= 0.25 {
                        progressAt = ProcessInfo.processInfo.systemUptime
                        progress(Int(sent * 100 / max(1, length)))
                    }
                }
                await disk.close(handle); try await channel.checkReply()
            } catch { await disk.close(handle); throw error }
        }
    }
    func stop() {
        addMode(false); generation = UUID(); listener?.cancel(); listener = nil; port = 0
        pairing?.socket.close()
        disk.stop()
        for socket in sockets.values { socket.close() }
    }
    @MainActor func synchronize(_ id: String, payload: Data) async throws -> Data {
        guard let peer = peers[id], !payload.isEmpty, payload.count <= DeviceWire.maxSync else { throw DeviceError.invalid }
        var result = Data()
        try await use(peer.0, key: peer.1) { channel in
            try await channel.send(DeviceMessage(op: "sync", size: Int64(payload.count)))
            try await channel.checkReply(); try await channel.sendBytes(payload)
            let response = try await channel.reply()
            guard response.ok, let count = response.size else { throw DeviceError.declined }
            result = try await channel.readBytes(count)
        }
        return result
    }
}
