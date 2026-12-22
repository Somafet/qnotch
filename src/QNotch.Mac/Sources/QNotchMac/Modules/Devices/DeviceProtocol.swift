import Foundation
import CryptoKit
import Network

enum DeviceError: Error { case invalid, declined, unavailable, disconnected, pairAgain }

struct DevicePeer: Codable, Equatable {
    let id: String
    let name: String
    var host: String
    let port: Int
    var receive: Bool = true
    var syncNotes = false
    var syncClipboard = false
    init(id: String, name: String, host: String, port: Int, receive: Bool = true, syncNotes: Bool = false, syncClipboard: Bool = false) {
        self.id = id; self.name = name; self.host = host; self.port = port; self.receive = receive
        self.syncNotes = syncNotes; self.syncClipboard = syncClipboard
    }
    var credential = UUID().uuidString
    var address: String { port == 45874 ? host : "\(host):\(port)" }
    static func ordered(_ a: Self, _ b: Self) -> Bool { (a.name, a.id) < (b.name, b.id) }
}

struct DeviceMessage: Codable {
    let op: String
    var name: String? = nil
    var text: String? = nil
    var size: Int64? = nil
}
struct DeviceReply: Codable {
    let ok: Bool
    var error: String? = nil
    var id: String? = nil
    var name: String? = nil
    var size: Int64? = nil
}
struct DeviceHello: Codable { let v: Int; let id: String; let pair: Bool; let nonce: Data? }

enum DeviceWire {
    static let chunk = 65536
    static let maxFile: Int64 = 2147483648
    static let maxSync = 8 * 1024 * 1024
    static func validID(_ value: String) -> Bool { UUID(uuidString: value)?.uuidString.lowercased() == value }
    static func randomKey() -> Data { SymmetricKey(size: .bits256).withUnsafeBytes { Data($0) } }
    static func localAddress(_ host: String) -> Bool {
        let parts = host.split(separator: ".", omittingEmptySubsequences: false)
        guard parts.count == 4 else { return false }
        let bytes = parts.compactMap { UInt8($0) }
        guard bytes.count == 4, zip(parts, bytes).allSatisfy({ String($0.1) == $0.0 }) else { return false }
        return bytes[0] == 10 || bytes[0] == 127 || (bytes[0] == 192 && bytes[1] == 168) ||
            (bytes[0] == 172 && (16...31).contains(bytes[1])) || (bytes[0] == 169 && bytes[1] == 254) ||
            (bytes[0] == 100 && (64...127).contains(bytes[1]))
    }
    static func validateName(_ name: String) throws {
        let stem = name.split(separator: ".", omittingEmptySubsequences: false).first.map(String.init)?.uppercased() ?? ""
        let reserved = ["CON", "PRN", "AUX", "NUL"] + (1...9).flatMap { ["COM\($0)", "LPT\($0)"] }
        guard !name.isEmpty, name.utf8.count <= 180, name != ".", name != "..", !name.hasSuffix("."), !name.hasSuffix(" "),
              !name.unicodeScalars.contains(where: { CharacterSet.controlCharacters.contains($0) || "<>:\"/\\|?*".unicodeScalars.contains($0) }),
              !reserved.contains(stem) else { throw DeviceError.invalid }
    }
    static func connectionKey(secret: Data, challenge: Data, hello: Data) -> Data {
        let input = challenge + Data(SHA256.hash(data: hello)) + Data("qnotch-devices-v1".utf8)
        return Data(HMAC<SHA256>.authenticationCode(for: input, using: SymmetricKey(data: secret)))
    }
    static func aad(challenge: Data, direction: UInt8, sequence: UInt64) -> Data {
        var value = sequence.bigEndian
        return challenge + Data([direction]) + withUnsafeBytes(of: &value) { Data($0) }
    }
    static func seal(key: Data, plain: Data, aad: Data, nonce: Data? = nil) throws -> Data {
        guard plain.count <= chunk else { throw DeviceError.invalid }
        let n = try nonce.map { try AES.GCM.Nonce(data: $0) } ?? AES.GCM.Nonce()
        guard let box = try AES.GCM.seal(plain, using: SymmetricKey(data: key), nonce: n, authenticating: aad).combined else { throw DeviceError.invalid }
        return box
    }
    static func open(key: Data, box: Data, aad: Data) throws -> Data {
        guard (28...(chunk + 28)).contains(box.count) else { throw DeviceError.invalid }
        return try AES.GCM.open(AES.GCM.SealedBox(combined: box), using: SymmetricKey(data: key), authenticating: aad)
    }
}

/// Exactly one reader and writer per connection. Network.framework owns socket I/O on a utility queue.
final class DeviceSocket {
    var peerID: String?
    let connection: NWConnection
    private let deadline = DispatchSource.makeTimerSource(queue: DispatchQueue.global(qos: .utility))
    init(_ connection: NWConnection, timeout: TimeInterval = 120) {
        self.connection = connection
        deadline.setEventHandler { [weak self] in self?.close() }
        deadline.schedule(deadline: .now() + timeout); deadline.resume()
        connection.start(queue: DispatchQueue.global(qos: .utility))
    }
    func close() { deadline.cancel(); connection.cancel() }
    func setDeadline(after timeout: TimeInterval) { deadline.schedule(deadline: .now() + timeout) }
    func write(_ bytes: Data) async throws {
        try Task.checkCancellation()
        try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Void, Error>) in
            connection.send(content: bytes, completion: .contentProcessed { error in
                if let error { continuation.resume(throwing: error) } else { continuation.resume() }
            })
        }
    }
    func read(_ count: Int) async throws -> Data {
        var bytes = Data()
        while bytes.count < count {
            try Task.checkCancellation()
            let remaining = count - bytes.count
            let piece: Data = try await withCheckedThrowingContinuation { continuation in
                connection.receive(minimumIncompleteLength: 1, maximumLength: remaining) { data, _, _, error in
                    if let error { continuation.resume(throwing: error) }
                    else if let data, !data.isEmpty { continuation.resume(returning: data) }
                    else { continuation.resume(throwing: DeviceError.disconnected) }
                }
            }
            bytes.append(piece)
        }
        return bytes
    }
    func readChallenge() async throws -> Data {
        do { return try await read(32) }
        catch DeviceError.disconnected, NWError.posix(.ECONNRESET) {
            // Network.framework can report EOF for our own timeout cancellation too.
            guard !deadline.isCancelled, !Task.isCancelled else { throw DeviceError.unavailable }
            throw DeviceError.pairAgain
        }
    }
    func writePacket(_ bytes: Data) async throws {
        var size = UInt32(bytes.count).bigEndian
        try await write(withUnsafeBytes(of: &size) { Data($0) } + bytes)
    }
    func readPacket(max: Int) async throws -> Data {
        let header = try await read(4)
        let size = header.reduce(UInt32(0)) { ($0 << 8) | UInt32($1) }
        guard size > 0, size <= max else { throw DeviceError.invalid }
        return try await read(Int(size))
    }
}

final class DeviceChannel {
    let socket: DeviceSocket
    let key: Data
    let challenge: Data
    let client: Bool
    private var sent: UInt64 = 0
    private var received: UInt64 = 0
    private let idleTimeout: TimeInterval?
    init(socket: DeviceSocket, key: Data, challenge: Data, client: Bool, idleTimeout: TimeInterval?) {
        self.idleTimeout = idleTimeout
        self.socket = socket; self.key = key; self.challenge = challenge; self.client = client
    }
    func send(_ plain: Data) async throws {
        let aad = DeviceWire.aad(challenge: challenge, direction: client ? 0 : 1, sequence: sent)
        sent += 1
        try await socket.writePacket(DeviceWire.seal(key: key, plain: plain, aad: aad))
        if let idleTimeout { socket.setDeadline(after: idleTimeout) }
    }
    func read() async throws -> Data {
        let aad = DeviceWire.aad(challenge: challenge, direction: client ? 1 : 0, sequence: received)
        received += 1
        let plain = try DeviceWire.open(key: key, box: await socket.readPacket(max: DeviceWire.chunk + 28), aad: aad)
        if let idleTimeout { socket.setDeadline(after: idleTimeout) }
        return plain
    }
    func send<T: Encodable>(_ value: T) async throws { try await send(JSONEncoder().encode(value)) }
    func reply() async throws -> DeviceReply { try JSONDecoder().decode(DeviceReply.self, from: await read()) }
    func checkReply() async throws { guard try await reply().ok else { throw DeviceError.declined } }
    func sendBytes(_ data: Data) async throws {
        var offset = 0
        while offset < data.count { let end = min(data.count, offset + DeviceWire.chunk); try await send(data.subdata(in: offset..<end)); offset = end }
    }
    func readBytes(_ count: Int64) async throws -> Data {
        guard count > 0, count <= DeviceWire.maxSync else { throw DeviceError.invalid }
        var data = Data()
        while data.count < count {
            let chunk = try await read()
            guard !chunk.isEmpty, chunk.count <= count - Int64(data.count) else { throw DeviceError.invalid }
            data.append(chunk)
        }
        return data
    }
}

/// Shutdown can unlink open parts synchronously while actor I/O unwinds. The lock makes file
/// creation and shutdown atomic relative to each other; no part can appear after stop's sweep.
private final class IncomingFiles: @unchecked Sendable {
    private let lock = NSLock()
    private var stopped = false
    private var paths: Set<URL> = []
    func create(_ path: URL) throws -> FileHandle {
        lock.lock(); defer { lock.unlock() }
        guard !stopped else { throw DeviceError.unavailable }
        try FileManager.default.createDirectory(at: path.deletingLastPathComponent(), withIntermediateDirectories: true)
        guard !FileManager.default.fileExists(atPath: path.path), FileManager.default.createFile(atPath: path.path, contents: nil) else { throw DeviceError.unavailable }
        do { let file = try FileHandle(forWritingTo: path); paths.insert(path); return file }
        catch { try? FileManager.default.removeItem(at: path); throw error }
    }
    func commit(_ path: URL, target: URL) throws -> URL {
        lock.lock(); defer { lock.unlock() }
        guard !stopped else { throw DeviceError.unavailable }
        let stem = target.deletingPathExtension().lastPathComponent
        let suffix = target.pathExtension.isEmpty ? "" : "." + target.pathExtension
        var destination = target, index = 1
        while renamex_np(path.path, destination.path, UInt32(RENAME_EXCL)) != 0 {
            guard errno == EEXIST else { throw DeviceError.unavailable }
            index += 1
            destination = target.deletingLastPathComponent().appendingPathComponent("\(stem) (\(index))" + suffix)
        }
        paths.remove(path)
        return destination
    }
    func discard(_ path: URL) {
        lock.lock(); defer { lock.unlock() }
        try? FileManager.default.removeItem(at: path); paths.remove(path)
    }
    func stop() {
        lock.lock(); defer { lock.unlock() }
        stopped = true
        for path in paths { try? FileManager.default.removeItem(at: path) }
        paths.removeAll()
    }
}

/// File work is serialized off the main thread. Only bounded chunks cross the actor boundary.
actor DeviceDisk {
    private let incoming = IncomingFiles()
    nonisolated func stop() { incoming.stop() }
    func prepare(_ path: URL) throws -> FileHandle {
        try incoming.create(path)
    }
    func append(_ data: Data, to file: FileHandle) throws { try file.write(contentsOf: data) }
    func finish(_ file: FileHandle, part: URL, target: URL) throws -> URL {
        try file.synchronize(); try file.close(); return try incoming.commit(part, target: target)
    }
    func discard(_ file: FileHandle?, part: URL) { try? file?.close(); incoming.discard(part) }
    func saveText(_ text: String, at url: URL) throws {
        let part = url.appendingPathExtension("part"), file = try incoming.create(part)
        do { try file.write(contentsOf: Data(text.utf8)); try file.synchronize(); try file.close(); _ = try incoming.commit(part, target: url) }
        catch { try? file.close(); incoming.discard(part); throw error }
    }
    func open(_ url: URL) throws -> (FileHandle, Int64) {
        let handle = try FileHandle(forReadingFrom: url)
        do { let size = try handle.seekToEnd(); try handle.seek(toOffset: 0); return (handle, Int64(size)) }
        catch { try? handle.close(); throw error }
    }
    func read(_ file: FileHandle, count: Int) throws -> Data { try file.read(upToCount: count) ?? Data() }
    func close(_ file: FileHandle) { try? file.close() }
}

extension DeviceWire {
    static func displayName(_ value: String) -> String {
        let clean = value.components(separatedBy: CharacterSet.controlCharacters.union(.newlines)).joined(separator: " ")
        var name = ""
        for character in clean.trimmingCharacters(in: .whitespacesAndNewlines) {
            guard name.utf16.count + character.utf16.count <= 80 else { break }
            name.append(character)
        }
        return name.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    static func address(_ input: String) -> DevicePeer? {
        let parts = input.split(separator: ":", omittingEmptySubsequences: false)
        guard (1...2).contains(parts.count), localAddress(String(parts[0])) else { return nil }
        let value = parts.count == 1 ? "45874" : String(parts[1])
        guard value.allSatisfy({ $0.isNumber }), let port = UInt16(value), port > 0 else { return nil }
        return DevicePeer(id: "", name: input, host: String(parts[0]), port: Int(port))
    }
}
