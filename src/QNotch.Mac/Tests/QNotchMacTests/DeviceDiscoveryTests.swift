import Network
import XCTest
@testable import QNotchMac

final class DeviceDiscoveryTests: XCTestCase {
    final class Fake: DeviceDiscovery {
        var running = false
        func start(_ listener: DeviceAdvertiser, id: String, name: String, changed: @escaping ([DevicePeer], Bool) -> Void) {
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

    private final class Advertiser: DeviceAdvertiser {
        var service: NWListener.Service?
    }

    private final class Browser: DeviceBrowser {
        var state: ((NWBrowser.State) -> Void)?
        var results: ((Set<NWBrowser.Result>) -> Void)?
        var running = false
        func start(state: @escaping (NWBrowser.State) -> Void, results: @escaping (Set<NWBrowser.Result>) -> Void) {
            self.state = state
            self.results = results
            running = true
        }
        func cancel() { running = false }
    }

    @MainActor func testPermissionRequiresDenialAndReadvertisesOnAllow() async throws {
        var browsers: [Browser] = []
        let discovery = BonjourDiscovery { _ in
            let browser = Browser()
            browsers.append(browser)
            return browser
        }
        let listener = Advertiser()
        var updates: [Bool] = []
        discovery.start(listener, id: "test", name: "Test") { _, denied in updates.append(denied) }
        let first = try XCTUnwrap(browsers.first)
        XCTAssertTrue(first.running)
        XCTAssertEqual(listener.service?.name, "test")
        first.state?(.ready)
        try await Task.sleep(nanoseconds: 5_200_000_000)
        XCTAssertEqual(updates, [false])
        let policy = NWError.dns(Int32(kDNSServiceErr_PolicyDenied))
        first.state?(.waiting(policy))
        XCTAssertEqual(updates.last, true)
        XCTAssertNil(listener.service)
        first.state?(.ready)
        XCTAssertEqual(updates.last, false)
        XCTAssertEqual(listener.service?.name, "test")
        first.state?(.failed(policy))
        XCTAssertEqual(updates.last, true)
        XCTAssertNil(listener.service)
        try await Task.sleep(nanoseconds: 1_300_000_000)
        XCTAssertEqual(browsers.count, 2)
        let second = try XCTUnwrap(browsers.last)
        XCTAssertTrue(second.running)
        first.state?(.ready)
        XCTAssertNil(listener.service)
        second.state?(.ready)
        XCTAssertEqual(updates.last, false)
        XCTAssertEqual(listener.service?.name, "test")
        let count = updates.count
        discovery.stop()
        XCTAssertFalse(second.running)
        second.state?(.ready)
        second.results?([])
        XCTAssertEqual(updates.count, count)
        XCTAssertNil(listener.service)
    }

    @MainActor func testStopDuringPermissionRetryDoesNotRestartDiscovery() async throws {
        let listener = Advertiser(), browser = Browser()
        var starts = 0
        let discovery = BonjourDiscovery { _ in starts += 1; return browser }
        discovery.start(listener, id: "test", name: "Test") { _, _ in }
        browser.state?(.failed(.dns(Int32(kDNSServiceErr_PolicyDenied))))
        discovery.stop()
        browser.state?(.ready)
        try await Task.sleep(nanoseconds: 1_300_000_000)
        XCTAssertEqual(starts, 1)
        XCTAssertFalse(browser.running)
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
