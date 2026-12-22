import AppKit
import Network
import Security
import QNotchMacCore
import XCTest
@testable import QNotchMac

final class DeviceConnectionTests: XCTestCase {
    private let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
    private let localID = UUID().uuidString.lowercased()
    private let key = DeviceWire.randomKey()
    private var reads = 0

    override func tearDown() {
        try? FileManager.default.removeItem(at: root)
        super.tearDown()
    }

    @MainActor private func host() async throws -> DeviceNode {
        let node = DeviceNode(id: UUID().uuidString.lowercased(), name: "Remote", inbox: root)
        try await node.start(port: 0)
        return node
    }

    @MainActor private func start(_ peer: DevicePeer, initial: Keychain.Lookup = .missing, retry: (() -> Void)? = nil) -> DevicesModule {
        let module = DevicesModule(discovery: DeviceDiscoveryTests.Fake(), inbox: root) { [self] service in
            XCTAssertEqual(service, "QNotch/Devices/" + peer.credential)
            reads += 1
            if reads == 1 { return initial }
            retry?()
            return .value(key.base64EncodedString())
        }
        let context = ModuleContext(settings: .init(directory: root), registries: ModuleRegistries(), shell: nil)
        XCTAssertTrue(context.settings.save("devices", DevicesSettings(id: localID, enabled: true, port: 0, peers: [peer])))
        module.initialize(context)
        return module
    }

    @MainActor private func expect(_ module: DevicesModule, _ status: String, file: StaticString = #filePath, line: UInt = #line) async throws {
        let id = try XCTUnwrap(module.peers.first?.id)
        for _ in 0..<1300 {
            if let value = module.checks[id], value != "Checking…" { break }
            try await Task.sleep(nanoseconds: 10_000_000)
        }
        XCTAssertEqual(module.checks[id], status, file: file, line: line)
    }

    func testKeychainErrorsDistinguishAbsenceFromRefusal() {
        XCTAssertEqual(Keychain.Lookup(status: errSecItemNotFound, data: nil), .missing)
        for status in [errSecUserCanceled, errSecAuthFailed, errSecInteractionNotAllowed] {
            XCTAssertEqual(Keychain.Lookup(status: status, data: nil), .refused)
        }
    }

    @MainActor func testRefusedKeyIsRetriedOnlyOnCheckAndRestoresSharing() async throws {
        let remote = try await host()
        let peer = DevicePeer(id: remote.id, name: remote.name, host: "127.0.0.1", port: remote.port, syncNotes: true)
        remote.restore(DevicePeer(id: localID, name: "Local", host: peer.host, port: 0, syncNotes: true), key: key)
        let module = start(peer, initial: .refused)
        defer { module.stop(); remote.stop() }
        let refused = "Allow Keychain access, then check the connection."
        try await expect(module, refused)
        let node = try XCTUnwrap(module.node)
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 460, height: 900), styleMask: [.borderless], backing: .buffered, defer: true)
        window.contentView = DevicesSettingsView(module: module)
        try await expect(module, refused)
        XCTAssertEqual(reads, 1)
        let synced = expectation(description: "Sync resumes on the original node")
        remote.exchange = { _, payload in synced.fulfill(); return payload }
        module.context.registries.sharedText.register(SharedTextSource(id: "note", order: 10, read: { "Note" }, apply: { _ in }))
        for _ in 0..<300 where module.sync.status != L.t("devices.offline") { try await Task.sleep(nanoseconds: 10_000_000) }
        XCTAssertEqual(module.sync.status, L.t("devices.offline"))
        module.check(peer)
        try await expect(module, "Reachable")
        XCTAssertTrue(module.node === node)
        XCTAssertEqual(reads, 2)
        module.check(peer)
        try await expect(module, "Reachable")
        XCTAssertEqual(reads, 2)
        await fulfillment(of: [synced], timeout: 4)
    }

    @MainActor func testMissingLocalThenMissingRemoteKeyAndFailureAfterChallenge() async throws {
        let remote = try await host()
        let peer = DevicePeer(id: remote.id, name: remote.name, host: "127.0.0.1", port: remote.port)
        let module = start(peer)
        defer { module.stop(); remote.stop() }
        try await expect(module, "Pair again to reconnect")
        module.check(peer)
        try await expect(module, "Pair again to reconnect")
        XCTAssertEqual(module.node?.devices, [peer])
        let local = DevicePeer(id: localID, name: "Local", host: peer.host, port: 0)
        remote.restore(local, key: DeviceWire.randomKey())
        module.check(peer)
        try await expect(module, "Not reachable")
        remote.restore(local, key: key)
        module.check(peer)
        try await expect(module, "Reachable")
        XCTAssertEqual(reads, 2)
    }

    @MainActor func testTurningSharingOffDuringRetryDiscardsTheKey() async throws {
        let peer = DevicePeer(id: UUID().uuidString.lowercased(), name: "Remote", host: "127.0.0.1", port: 45874)
        let reading = expectation(description: "Waiting for Keychain")
        let resume = DispatchSemaphore(value: 0)
        let module = start(peer) {
            reading.fulfill()
            _ = resume.wait(timeout: .now() + 3)
        }
        defer { module.stop() }
        try await expect(module, "Pair again to reconnect")
        let original = try XCTUnwrap(module.node)
        module.check(peer)
        await fulfillment(of: [reading], timeout: 2)
        module.sharing(false)
        resume.signal()
        try await Task.sleep(nanoseconds: 100_000_000)
        XCTAssertTrue(original.devices.isEmpty)
        XCTAssertNil(module.node)
        XCTAssertTrue(module.checks.isEmpty)
    }

    @MainActor func testOfflinePeerAfterKeyRecovery() async throws {
        let remote = try await host()
        let peer = DevicePeer(id: remote.id, name: remote.name, host: "127.0.0.1", port: remote.port)
        remote.stop()
        let module = start(peer)
        defer { module.stop() }
        try await expect(module, "Pair again to reconnect")
        module.check(peer)
        try await expect(module, "Not reachable")
        XCTAssertEqual(reads, 2)
    }

    @MainActor func testSilentPeerHasTenSecondsToSendChallenge() async throws {
        let listener = try NWListener(using: .tcp, on: .any)
        let ready = expectation(description: "Listening")
        var accepted: NWConnection?
        listener.newConnectionHandler = { connection in
            Task { @MainActor in
                accepted = connection
                connection.start(queue: .main)
            }
        }
        listener.stateUpdateHandler = { if case .ready = $0 { ready.fulfill() } }
        listener.start(queue: .main)
        defer { accepted?.cancel(); listener.cancel() }
        await fulfillment(of: [ready], timeout: 3)
        let peer = DevicePeer(id: UUID().uuidString.lowercased(), name: "Silent", host: "127.0.0.1", port: Int(try XCTUnwrap(listener.port).rawValue))
        let module = start(peer)
        defer { module.stop() }
        try await expect(module, "Pair again to reconnect")
        let start = ProcessInfo.processInfo.systemUptime
        module.check(peer)
        try await expect(module, "Not reachable")
        XCTAssertNotNil(accepted)
        XCTAssertEqual(ProcessInfo.processInfo.systemUptime - start, 10, accuracy: 1)
    }
}
