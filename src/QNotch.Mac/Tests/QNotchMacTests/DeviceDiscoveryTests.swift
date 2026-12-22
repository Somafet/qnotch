import Network
import XCTest
@testable import QNotchMac

final class DeviceDiscoveryTests: XCTestCase {
    final class Fake: DeviceDiscovery {
        var running = false
        func start(_ listener: NWListener, id: String, name: String, changed: @escaping ([DevicePeer], Bool) -> Void) {
            running = true
            changed([], true)
        }
        func stop() { running = false }
    }

    func testAddressChoiceAndHints() {
        let own = "192.168.1.45", lan = "192.168.1.25", vpn = "100.72.1.3", link = "169.254.1.2"
        let networks = [DeviceNetwork(host: own, mask: inet_addr("255.255.255.0"))]
        let pc = ["172.20.16.1", "172.17.0.1", lan, vpn]
        XCTAssertEqual(DeviceNetwork.best(pc, on: networks), lan)
        XCTAssertEqual(DeviceNetwork.best([own, link, vpn, "172.17.0.1"], on: networks), "172.17.0.1")
        XCTAssertEqual(DeviceNetwork.best([own, link, vpn], on: networks), vpn)
        XCTAssertEqual(DeviceNetwork.best([own, link], on: networks), link)
        XCTAssertEqual(DeviceNetwork.best([own], on: networks), own)
        XCTAssertNil(DeviceNetwork.best(["not an address", "8.8.8.8"], on: networks))
        XCTAssertEqual(DeviceNetwork.hints([vpn, link, own, own, "127.0.0.1"]), [own, vpn])
        XCTAssertEqual(DeviceNetwork.hints([link, vpn]), [vpn])
        XCTAssertEqual(DeviceNetwork.hints([link]), [link])
    }

    @MainActor func testDiscoveryOnlyWhileAdding() async throws {
        let discovery = Fake()
        let node = DeviceNode(id: UUID().uuidString.lowercased(), name: "Test", inbox: FileManager.default.temporaryDirectory, discovery: discovery)
        var denied = false
        node.found = { _, permission in denied = permission }
        try await node.start(port: 0)
        XCTAssertFalse(discovery.running)
        node.addMode(true)
        XCTAssertTrue(denied && discovery.running)
        node.addMode(false)
        XCTAssertFalse(discovery.running)
        node.addMode(true)
        node.stop()
        XCTAssertFalse(discovery.running)
        XCTAssertEqual(BonjourDiscovery.advertisedName(String(repeating: "🍎", count: 51)).utf8.count, 200)
        XCTAssertEqual(DeviceWire.displayName("One\nTwo"), "One Two")
    }

    @MainActor func testPermissionRequiresDenialAndReadvertisesOnAllow() async throws {
        var browser: NWBrowser?
        let discovery = BonjourDiscovery { browser = $0 }
        let listener = try NWListener(using: .tcp)
        defer { discovery.stop(); listener.cancel() }
        var denied = false
        discovery.start(listener, id: "test", name: "Test") { _, value in denied = value }
        let first = try XCTUnwrap(browser)
        first.stateUpdateHandler?(.ready)
        try await Task.sleep(nanoseconds: 5_200_000_000)
        XCTAssertFalse(denied)
        let policy = NWError.dns(Int32(kDNSServiceErr_PolicyDenied))
        first.stateUpdateHandler?(.waiting(policy))
        XCTAssertTrue(denied)
        XCTAssertNil(listener.service)
        first.stateUpdateHandler?(.ready)
        XCTAssertFalse(denied)
        XCTAssertEqual(listener.service?.name, "test")
        first.stateUpdateHandler?(.failed(policy))
        XCTAssertTrue(denied)
        try await Task.sleep(nanoseconds: 1_300_000_000)
        XCTAssertFalse(first === browser)
        browser?.stateUpdateHandler?(.ready)
        XCTAssertFalse(denied)
        XCTAssertEqual(listener.service?.name, "test")
        discovery.stop()
        first.stateUpdateHandler?(.ready)
        XCTAssertNil(listener.service)
    }

    @MainActor func testLiveBonjourWithdrawal() async throws {
        guard ProcessInfo.processInfo.environment["QNOTCH_TEST_BONJOUR"] == "1" else { throw XCTSkip("Set QNOTCH_TEST_BONJOUR=1 to advertise on the local network.") }
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let a = DeviceNode(id: UUID().uuidString.lowercased(), name: "Discovery A", inbox: root.appendingPathComponent("a"), discovery: BonjourDiscovery())
        let b = DeviceNode(id: UUID().uuidString.lowercased(), name: "Discovery B", inbox: root.appendingPathComponent("b"), discovery: BonjourDiscovery())
        defer { a.stop(); b.stop(); try? FileManager.default.removeItem(at: root) }
        let appeared = expectation(description: "Found listener"), vanished = expectation(description: "Withdrawal while listener stays up")
        var found: DevicePeer?, removed = false
        a.found = { [weak b] peers, denied in
            XCTAssertFalse(denied)
            let current = peers.first { $0.id == b?.id }
            if found == nil, let current { found = current; appeared.fulfill() }
            if found != nil, current == nil, !removed { removed = true; vanished.fulfill() }
        }
        for node in [a, b] {
            try await node.start(port: 0)
            node.addMode(true)
            node.persist = { _, _ in true }
            node.showingCode = { [weak node] _, _ in node?.confirm() }
        }
        await fulfillment(of: [appeared], timeout: 12)
        let peer = try XCTUnwrap(found)
        XCTAssertEqual(peer.port, b.port)
        b.addMode(false)
        await fulfillment(of: [vanished], timeout: 12)
        let again = expectation(description: "Rediscovered")
        a.addMode(false)
        var rediscovered = false
        a.found = { [weak b] peers, _ in
            if !rediscovered, peers.contains(where: { $0.id == b?.id }) { rediscovered = true; again.fulfill() }
        }
        a.addMode(true); b.addMode(true)
        await fulfillment(of: [again], timeout: 12)
        try await a.pair(peer)
        for _ in 0..<100 where b.adding { try await Task.sleep(nanoseconds: 10_000_000) }
        XCTAssertFalse(b.adding)
        try await a.send(b.id, text: "After withdrawal")
    }
}
