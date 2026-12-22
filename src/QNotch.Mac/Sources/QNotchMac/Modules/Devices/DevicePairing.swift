import CryptoKit
import Foundation

struct PairPacket: Codable {
    var v: Int?
    var id: String?
    var pair: Bool?
    var name: String?
    var port: Int?
    var commit: Data?
    var key: Data?
    var nonce: Data?

    func peer(host: String, excluding ownID: String) throws -> DevicePeer {
        guard v == 1, let id, DeviceWire.validID(id), id != ownID,
              let name, !name.isEmpty, name.utf16.count <= 80, name == DeviceWire.displayName(name),
              let port, (1...65535).contains(port) else { throw DeviceError.invalid }
        return DevicePeer(id: id, name: name, host: host, port: port)
    }

    func point(commitment: Data? = nil) throws -> P256.KeyAgreement.PublicKey {
        guard let key, key.count == 65, key.first == 4, let nonce, nonce.count == 32 else { throw DeviceError.invalid }
        if let commitment {
            let hash = PairKeys.commit(key, nonce)
            guard SymmetricKey(data: hash) == SymmetricKey(data: commitment) else { throw DeviceError.invalid }
        }
        return try P256.KeyAgreement.PublicKey(x963Representation: key)
    }

    func encoded() throws -> Data {
        let bytes = try JSONEncoder().encode(self)
        guard bytes.count <= 1024 else { throw DeviceError.invalid }
        return bytes
    }
}

struct PairKeys {
    let transcript: Data
    let channel: Data
    let permanent: Data
    let code: String

    static func commit(_ key: Data, _ nonce: Data) -> Data {
        Data(SHA256.hash(data: Data("qnotch-pair-commit-v1".utf8) + key + nonce))
    }

    init(_ own: P256.KeyAgreement.PrivateKey, _ other: P256.KeyAgreement.PublicKey, packets: [Data]) throws {
        let label = Data("qnotch-pair-v1".utf8)
        var hash = SHA256()
        hash.update(data: label)
        for packet in packets {
            withUnsafeBytes(of: UInt32(packet.count).bigEndian) { hash.update(bufferPointer: $0) }
            hash.update(data: packet)
        }
        transcript = Data(hash.finalize())
        let secret = try own.sharedSecretFromKeyAgreement(with: other)
        let keys = HKDF<SHA256>.deriveKey(inputKeyMaterial: secret.withUnsafeBytes { SymmetricKey(data: $0) },
                                          salt: transcript, info: label, outputByteCount: 72).withUnsafeBytes { Data($0) }
        channel = keys.prefix(32)
        permanent = keys.subdata(in: 32..<64)
        let number = keys.suffix(8).reduce(UInt64(0)) { ($0 << 8) | UInt64($1) }
        code = String(format: "%06d", Int(number % 1_000_000))
    }
}

enum PairFailure: Error { case unreachable, cancelled, remoteCancel, stopped, save }

final class DevicePairing {
    let socket: DeviceSocket
    let target: DevicePeer
    let client: Bool
    var code: String?
    var peer: DevicePeer?
    var cancelled = false
    var confirmationTimeout: TimeInterval = 120
    enum Event { case confirm, cancel, expired, message(String), disconnected }
    let events = AsyncStream<Event>.makeStream()
    private(set) var reader: Task<Void, Error>?

    init(_ socket: DeviceSocket, target: DevicePeer, client: Bool) {
        self.socket = socket; self.target = target; self.client = client
    }

    func exchange(id: String, name: String, port: Int, request: Data?) async throws -> PairKeys {
        let own = P256.KeyAgreement.PrivateKey(), nonce = DeviceWire.randomKey()
        let key = own.publicKey.x963Representation
        if let request {
            let initial = try JSONDecoder().decode(PairPacket.self, from: request)
            guard let commit = initial.commit, commit.count == 32, initial.key == nil, initial.nonce == nil else { throw DeviceError.invalid }
            peer = target
            let response = try PairPacket(v: 1, id: id, name: name, port: port, key: key, nonce: nonce).encoded()
            try await socket.writePacket(response)
            let reveal = try await socket.readPacket(max: 1024)
            let point = try JSONDecoder().decode(PairPacket.self, from: reveal).point(commitment: commit)
            return try PairKeys(own, point, packets: [request, response, reveal])
        }
        let initial = try PairPacket(v: 1, id: id, pair: true, name: name, port: port, commit: PairKeys.commit(key, nonce)).encoded()
        try await socket.writePacket(initial)
        let response = try await socket.readPacket(max: 1024)
        let packet = try JSONDecoder().decode(PairPacket.self, from: response)
        peer = try packet.peer(host: target.host, excluding: id)
        guard target.id.isEmpty || target.id == peer?.id else { throw DeviceError.invalid }
        let point = try packet.point()
        let reveal = try PairPacket(key: key, nonce: nonce).encoded()
        try await socket.writePacket(reveal)
        return try PairKeys(own, point, packets: [initial, response, reveal])
    }

    @MainActor func confirm(_ keys: PairKeys, save: @MainActor () async -> Bool) async throws {
        let channel = DeviceChannel(socket: socket, key: keys.channel, challenge: keys.transcript, client: client, idleTimeout: nil)
        let stream = events.continuation
        // Leave the socket one second to flush the encrypted cancellation.
        socket.setDeadline(after: confirmationTimeout + 1)
        let expiry = Task {
            try await Task.sleep(for: .seconds(confirmationTimeout))
            stream.yield(.expired)
        }
        reader = Task {
            defer { stream.yield(.disconnected) }
            for _ in 0..<2 {
                let message = try JSONDecoder().decode(DeviceMessage.self, from: await channel.read())
                stream.yield(.message(message.op))
                if message.op != "confirm" { return }
            }
        }
        defer { expiry.cancel(); reader?.cancel(); reader = nil; stream.finish() }

        func reject(_ op: String) async {
            // Closing with unread data can reset the peer before it sees our reason.
            socket.setDeadline(after: 1)
            try? await channel.send(DeviceMessage(op: op))
            if case .success = await reader?.result { _ = try? await socket.read(1) }
        }

        var local = false, remote = false, saved = false, sendFailed = false
        for await event in events.stream {
            if cancelled {
                if !saved { await reject("cancel") }
                throw PairFailure.cancelled
            }
            switch event {
            case .expired:
                if !saved { await reject("cancel") }
                throw PairFailure.stopped
            case .message("cancel"): throw PairFailure.remoteCancel
            case .message("failed"): throw PairFailure.save
            case .disconnected: throw PairFailure.stopped
            // A write can fail while the peer's reason is still in flight.
            case _ where sendFailed: continue
            case .confirm where !local:
                do { try await channel.send(DeviceMessage(op: "confirm")); local = true }
                catch { sendFailed = true; continue }
            case .message("confirm") where !remote: remote = true
            case .message("saved") where saved: return
            default: throw PairFailure.stopped
            }
            if local && remote {
                guard !cancelled else { continue }
                guard await save() else {
                    await reject("failed")
                    throw PairFailure.save
                }
                guard !cancelled else { continue }
                do { try await channel.send(DeviceMessage(op: "saved")); saved = true }
                catch { sendFailed = true }
            }
        }
        throw PairFailure.stopped
    }
}
