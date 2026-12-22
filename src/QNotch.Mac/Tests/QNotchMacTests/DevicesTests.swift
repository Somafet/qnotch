import CryptoKit
import Network
import AppKit
import Foundation
import XCTest
@testable import QNotchMac

final class DevicesTests: XCTestCase {
    private var repository: URL {
        var path = URL(fileURLWithPath: #filePath)
        for _ in 0..<5 { path.deleteLastPathComponent() }
        return path
    }
    private func fixture() throws -> [String: String] {
        try JSONDecoder().decode([String: String].self, from: Data(contentsOf: repository.appendingPathComponent("tests/fixtures/devices/wire-v1.json")))
    }
    private func bytes(_ value: String) -> Data {
        var data = Data(), index = value.startIndex
        while index < value.endIndex {
            let next = value.index(index, offsetBy: 2); data.append(UInt8(value[index..<next], radix: 16)!); index = next
        }
        return data
    }
    func testIndependentWireVectorAndTampering() throws {
        let vector = try fixture()
        func data(_ key: String) -> Data { bytes(vector[key]!) }
        let key = DeviceWire.connectionKey(secret: data("secret"), challenge: data("challenge"), hello: data("hello"))
        XCTAssertEqual(key, data("key"))
        let aad = DeviceWire.aad(challenge: data("challenge"), direction: 0, sequence: 0)
        XCTAssertEqual(aad, data("aad"))
        let box = try DeviceWire.seal(key: key, plain: data("plain"), aad: aad, nonce: data("nonce"))
        XCTAssertEqual(box, data("box"))
        XCTAssertEqual(try DeviceWire.open(key: key, box: box, aad: aad), data("plain"))
        XCTAssertThrowsError(try DeviceWire.open(key: key, box: box, aad: DeviceWire.aad(challenge: data("challenge"), direction: 1, sequence: 0)))
        XCTAssertThrowsError(try DeviceWire.open(key: key, box: box, aad: DeviceWire.aad(challenge: data("challenge"), direction: 0, sequence: 1)))
        var damaged = box; damaged[damaged.count - 1] ^= 1
        XCTAssertThrowsError(try DeviceWire.open(key: key, box: damaged, aad: aad))
    }
    func testPairVectorAndRejections() throws {
        let v = try JSONDecoder().decode([String: String].self, from: Data(contentsOf: repository.appendingPathComponent("tests/fixtures/devices/pair-v1.json")))
        func data(_ key: String) -> Data { bytes(v[key]!) }
        let packets = ["packet1", "packet2", "packet3"].map(data)
        let own = try P256.KeyAgreement.PrivateKey(rawRepresentation: data("responderPrivate"))
        let reveal = try JSONDecoder().decode(PairPacket.self, from: packets[2])
        let point = try reveal.point(commitment: data("commit"))
        XCTAssertEqual(try own.sharedSecretFromKeyAgreement(with: point).withUnsafeBytes { Data($0) }, data("shared"))
        let keys = try PairKeys(own, point, packets: packets)
        XCTAssertEqual(keys.transcript, data("transcript"))
        XCTAssertEqual(keys.channel, data("channelKey"))
        XCTAssertEqual(keys.permanent, data("pairKey"))
        XCTAssertTrue(keys.code == v["code"])
        let aad = DeviceWire.aad(challenge: keys.transcript, direction: 0, sequence: 0)
        XCTAssertEqual(try DeviceWire.open(key: keys.channel, box: data("confirmBox"), aad: aad), data("confirmPlain"))
        var wrong = data("commit"); wrong[31] ^= 1
        XCTAssertThrowsError(try reveal.point(commitment: wrong))
        var invalid = reveal; invalid.key = Data([4]) + Data(repeating: 0, count: 64)
        XCTAssertThrowsError(try invalid.point())
        let initial = try JSONDecoder().decode(PairPacket.self, from: packets[0])
        XCTAssertThrowsError(try initial.peer(host: "127.0.0.1", excluding: initial.id!))
    }

    @MainActor private func nodes(_ root: URL) async throws -> (DeviceNode, DeviceNode) {
        let a = DeviceNode(id: UUID().uuidString.lowercased(), name: "A", inbox: root.appendingPathComponent("a"))
        let b = DeviceNode(id: UUID().uuidString.lowercased(), name: "B", inbox: root.appendingPathComponent("b"))
        for node in [a, b] {
            node.persist = { _, _ in true }
            try await node.start(port: 0)
            node.addMode(true)
        }
        return (a, b)
    }

    private func target(_ node: DeviceNode) -> DevicePeer {
        DevicePeer(id: node.id, name: node.name, host: "127.0.0.1", port: node.port)
    }

    @MainActor private func settle(_ nodes: DeviceNode...) async throws {
        for _ in 0..<200 where nodes.contains(where: { $0.pairing != nil }) { try await Task.sleep(nanoseconds: 5_000_000) }
        XCTAssertFalse(nodes.contains(where: { $0.pairing != nil }))
    }

    @MainActor private func match(_ a: DeviceNode, _ b: DeviceNode, simultaneous: Bool = false) async throws {
        var codes: [String] = []
        for node in [a, b] {
            node.addMode(true)
            node.showingCode = { [weak node] _, code in codes.append(code); node?.confirm() }
        }
        if simultaneous {
            async let first: Void? = try? a.pair(target(b))
            async let second: Void? = try? b.pair(target(a))
            _ = await (first, second)
        } else { try await a.pair(target(b)) }
        try await settle(a, b)
        XCTAssertTrue(codes.count == 2 && codes.first == codes.last)
        XCTAssertEqual(a.devices.count, 1); XCTAssertEqual(b.devices.count, 1)
    }

    @MainActor func testCancelOnBothSidesBeforeAndAfterOneConfirmation() async throws {
        let (a, b) = try await nodes(repository)
        defer { a.stop(); b.stop() }
        for cancel in [a, b] {
            for confirm in [false, true] {
                var shown = 0, saves = 0
                for node in [a, b] {
                    node.persist = { _, _ in saves += 1; return true }
                    node.showingCode = { _, _ in
                        shown += 1
                        if shown == 2 {
                            if confirm { (cancel === a ? b : a).confirm() }
                            DispatchQueue.main.asyncAfter(deadline: .now() + 0.03) { cancel.cancelPairing() }
                        }
                    }
                }
                do { try await a.pair(target(b)); XCTFail() } catch {}
                try await settle(a, b)
                XCTAssertEqual(shown, 2); XCTAssertEqual(saves, 0)
                XCTAssertTrue(a.devices.isEmpty && b.devices.isEmpty)
                a.showingCode = { _, _ in }; b.showingCode = { _, _ in }
            }
        }
    }

    @MainActor func testTimeoutSendsCancelBeforeDisconnecting() async throws {
        let (a, b) = try await nodes(repository)
        defer { a.stop(); b.stop() }
        var here: PairFailure?, there: PairFailure?
        a.pairFailed = { failure, _ in here = failure }
        b.pairFailed = { failure, _ in there = failure }
        a.showingCode = { [weak a] _, _ in a?.pairing?.confirmationTimeout = 0.05 }
        b.showingCode = { [weak b] _, _ in b?.confirm() }
        do { try await a.pair(target(b)); XCTFail() } catch {}
        try await settle(a, b)
        XCTAssertEqual(here, .stopped); XCTAssertEqual(there, .remoteCancel)
        XCTAssertTrue(a.devices.isEmpty && b.devices.isEmpty)
    }

    @MainActor func testPeerFailureWhileSavingSurvivesFailedReply() async throws {
        for (op, expected) in [("failed", PairFailure.save), ("cancel", .remoteCancel), ("saved", .stopped)] {
            let (a, b) = try await nodes(repository)
            defer { a.stop(); b.stop() }
            let saving = expectation(description: "Saving")
            let reset = expectation(description: "Connection reset")
            let gate = AsyncStream<Void>.makeStream()
            defer { gate.continuation.finish() }
            var result: PairFailure?, commits: [Bool] = [], saves = 0
            b.showingCode = { [weak b] _, _ in b?.confirm() }
            b.pairFailed = { failure, _ in result = failure }
            b.finishSave = { commits.append($0); return true }
            b.persist = { _, _ in
                saves += 1
                saving.fulfill()
                for await _ in gate.stream { break }
                return true
            }
            let socket = DeviceSocket(NWConnection(host: "127.0.0.1", port: NWEndpoint.Port(rawValue: UInt16(b.port))!, using: .tcp), timeout: 5)
            defer { socket.close() }
            let pairing = DevicePairing(socket, target: target(b), client: true)
            let keys = try await pairing.exchange(id: a.id, name: a.name, port: a.port, request: nil)
            let channel = DeviceChannel(socket: socket, key: keys.channel, challenge: keys.transcript, client: true, idleTimeout: nil)
            try await channel.send(DeviceMessage(op: "confirm"))
            let reply = try JSONDecoder().decode(DeviceMessage.self, from: await channel.read())
            XCTAssertEqual(reply.op, "confirm")
            await fulfillment(of: [saving], timeout: 2)
            let attempt = try XCTUnwrap(b.pairing)
            let reader = try XCTUnwrap(attempt.reader)
            attempt.socket.connection.stateUpdateHandler = { state in
                if case .failed = state { reset.fulfill() }
            }
            try await channel.send(DeviceMessage(op: op))
            try await reader.value
            socket.connection.forceCancel()
            await fulfillment(of: [reset], timeout: 2)
            gate.continuation.finish()
            try await settle(b)
            XCTAssertEqual(result, expected, op)
            XCTAssertEqual(saves, 1)
            XCTAssertEqual(commits, [false])
            XCTAssertTrue(b.devices.isEmpty)
        }
    }

    @MainActor func testFailedStorageBothSidesAndRepair() async throws {
        for failClient in [true, false] {
            let (a, b) = try await nodes(repository)
            defer { a.stop(); b.stop() }
            let failing = failClient ? a : b
            for repair in [false, true] {
                let previous = a.devices + b.devices
                var rollback = false
                (failClient ? b : a).finishSave = { rollback = !$0; return true }
                failing.persist = { _, _ in false }
                do { try await match(a, b); XCTFail() } catch {}
                try await settle(a, b)
                XCTAssertTrue(rollback)
                XCTAssertEqual(previous, a.devices + b.devices)
                if repair { try await a.send(b.id) }
                failing.persist = { _, _ in true }
                try await match(a, b)
                XCTAssertNotEqual(previous, a.devices + b.devices)
                XCTAssertTrue(a.devices[0].receive)
                a.setReceive(b.id, false)
            }
        }
    }

    @MainActor func testBothClickPair() async throws {
        let (a, b) = try await nodes(repository)
        defer { a.stop(); b.stop() }
        try await match(a, b, simultaneous: true)
        try await a.send(b.id)
    }

    @MainActor func testRelayTerminatesTwoIndependentExchanges() async throws {
        let (a, b) = try await nodes(repository)
        let left = DeviceNode(id: b.id, name: b.name, inbox: repository)
        let right = DeviceNode(id: a.id, name: a.name, inbox: repository)
        try await left.start(port: 0); try await right.start(port: 0)
        left.addMode(true); right.addMode(true)
        defer { a.stop(); b.stop(); left.stop(); right.stop() }
        var codes: [String] = []
        a.showingCode = { _, code in codes.append(code); a.cancelPairing() }
        b.showingCode = { _, code in codes.append(code); b.cancelPairing() }
        async let incoming: Void? = try? a.pair(target(left))
        async let outgoing: Void? = try? right.pair(target(b))
        _ = await (incoming, outgoing)
        try await settle(a, b, left, right)
        XCTAssertTrue(codes.count == 2 && codes.first != codes.last)
        XCTAssertTrue(a.devices.isEmpty && b.devices.isEmpty)
        a.showingCode = { _, _ in }; b.showingCode = { _, _ in }
    }

    @MainActor func testInvalidPairingPacketsCloseBeforeCode() async throws {
        let (a, b) = try await nodes(repository)
        defer { a.stop(); b.stop() }
        var shown = false
        b.showingCode = { _, _ in shown = true }
        for kind in ["own", "commit", "point"] {
            let socket = DeviceSocket(NWConnection(host: "127.0.0.1", port: NWEndpoint.Port(rawValue: UInt16(b.port))!, using: .tcp), timeout: 2)
            defer { socket.close() }
            let key = kind == "point" ? Data([4]) + Data(repeating: 0, count: 64) : P256.KeyAgreement.PrivateKey().publicKey.x963Representation
            let nonce = DeviceWire.randomKey()
            let commit = kind == "commit" ? DeviceWire.randomKey() : PairKeys.commit(key, nonce)
            let request = PairPacket(v: 1, id: kind == "own" ? b.id : a.id, pair: true, name: a.name, port: a.port, commit: commit)
            try await socket.writePacket(request.encoded())
            if kind != "own" {
                _ = try await socket.readPacket(max: 1024)
                try await socket.writePacket(PairPacket(key: key, nonce: nonce).encoded())
            }
            do { _ = try await socket.read(1); XCTFail("Expected a close") } catch {}
            XCTAssertFalse(shown)
        }
    }

    @MainActor private func startFile(from a: DeviceNode, to b: DeviceNode, size: Int64, timeout: TimeInterval) async throws -> DeviceChannel {
        let secret = DeviceWire.randomKey()
        b.restore(target(a), key: secret)
        let socket = DeviceSocket(NWConnection(host: "127.0.0.1", port: NWEndpoint.Port(rawValue: UInt16(b.port))!, using: .tcp), timeout: timeout)
        let hello = try JSONEncoder().encode(DeviceHello(v: 1, id: a.id, pair: false, nonce: DeviceWire.randomKey()))
        try await socket.writePacket(hello)
        let challenge = try await socket.read(32)
        let key = DeviceWire.connectionKey(secret: secret, challenge: challenge, hello: hello)
        let channel = DeviceChannel(socket: socket, key: key, challenge: challenge, client: true, idleTimeout: timeout)
        try await channel.send(DeviceMessage(op: "file", name: "sample.bin", size: size))
        try await channel.checkReply()
        return channel
    }

    @MainActor func testSlowFileExtendsBothIdleDeadlines() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let (a, b) = try await nodes(root)
        defer { a.stop(); b.stop(); try? FileManager.default.removeItem(at: root) }
        b.idleTimeout = 1
        let channel = try await startFile(from: a, to: b, size: 6, timeout: 1)
        defer { channel.socket.close() }
        for byte in UInt8(0)..<6 {
            try await Task.sleep(for: .milliseconds(250))
            try await channel.send(Data([byte]))
        }
        try await channel.checkReply()
        XCTAssertEqual(try Data(contentsOf: b.inbox.appendingPathComponent("sample.bin")), Data(0..<6))
    }

    @MainActor func testTruncatedAndStalledFilesReportFailureAndRemoveParts() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let (a, b) = try await nodes(root)
        defer { a.stop(); b.stop(); try? FileManager.default.removeItem(at: root) }
        b.idleTimeout = 1
        for stall in [false, true] {
            let failed = expectation(description: "Incomplete transfer rejected")
            b.incomingFailed = { _, name in XCTAssertEqual(name, "sample.bin"); failed.fulfill() }
            let channel = try await startFile(from: a, to: b, size: 2, timeout: 5)
            defer { channel.socket.close() }
            try await channel.send(Data([1]))
            let start = ProcessInfo.processInfo.systemUptime
            if stall {
                try await Task.sleep(for: .milliseconds(600))
                try await channel.socket.write(Data([0, 0, 0, 30, 1]))
            } else { channel.socket.close() }
            await fulfillment(of: [failed], timeout: 2)
            if stall { XCTAssertEqual(ProcessInfo.processInfo.systemUptime - start, 1, accuracy: 0.3) }
            for _ in 0..<100 {
                if try FileManager.default.contentsOfDirectory(atPath: b.inbox.path).isEmpty { break }
                try await Task.sleep(for: .milliseconds(5))
            }
            XCTAssertTrue(try FileManager.default.contentsOfDirectory(atPath: b.inbox.path).isEmpty)
        }
    }

    func testAttemptWindow() {
        let quota = DeviceNode.Attempts()
        for i in 0..<5 { XCTAssertTrue(quota.accept(now: Double(i))) }
        XCTAssertFalse(quota.accept(now: 59.9))
        XCTAssertTrue(quota.accept(now: 60))
        XCTAssertFalse(quota.accept(now: 60))
    }

    @MainActor func testSendMenus() throws {
        _ = NSApplication.shared
        let routes = Registry<ShareRoute>()
        var targets: [ShareTarget] = []
        routes.register(ShareRoute(id: "test", order: 0) { targets })
        func menu(tooLong: Bool = false) -> NSMenu {
            let menu = NSMenu()
            routes.addTargets(to: menu, tooLong: tooLong) { _ in }
            return menu
        }
        XCTAssertEqual(menu().items.count, 0)
        targets.append(ShareTarget(name: "First", busy: false, sendFile: { _ in }, sendText: { _, _ in }))
        XCTAssertEqual(menu().items.first?.identifier?.rawValue, "devices-send-0")
        XCTAssertEqual(menu().items.first?.title, "Send to First")
        XCTAssertFalse(try XCTUnwrap(menu(tooLong: true).items.first).isEnabled)
        targets.append(ShareTarget(name: "Second", busy: true, sendFile: { _ in }, sendText: { _, _ in }))
        let submenu = try XCTUnwrap(menu().items.first?.submenu)
        XCTAssertEqual(submenu.items.map(\.title), ["First", "Second"])
        XCTAssertEqual(submenu.items.map(\.isEnabled), [true, false])
    }

    func testPairedDropTargets() {
        let peers = [DevicePeer(id: "peer", name: "Computer", host: "127.0.0.1", port: 45874)]
        let files = [URL(fileURLWithPath: "/first", isDirectory: false), URL(fileURLWithPath: "/second", isDirectory: false)]
        var destination: String?
        func send(_ id: String, _ paths: [URL]) { destination = id; XCTAssertEqual(paths, files) }
        let target = DevicesModule.dropTargets(peers, busy: false, files: files, send: send).first
        XCTAssertEqual(target?.id, "peer")
        XCTAssertEqual(target?.enabled, true)
        target?.drop(files)
        XCTAssertEqual(destination, "peer")
        XCTAssertEqual(DevicesModule.dropTargets(peers, busy: true, files: files, send: send).first?.enabled, false)
        XCTAssertEqual(DevicesModule.dropTargets(peers, busy: false, files: files + [URL(fileURLWithPath: "/tmp", isDirectory: true)], send: send).first?.enabled, false)
        XCTAssertTrue(DevicesModule.dropTargets([], busy: false, files: files, send: send).isEmpty)
    }
    func testNameLimitUsesUTF16AndTrimsAfterCutting() throws {
        let limit = String(repeating: "🍎", count: 40)
        let short = String(repeating: "a", count: 79)
        XCTAssertEqual(DeviceWire.displayName(limit + "x"), limit)
        XCTAssertEqual(DeviceWire.displayName(short + "🍎"), short)
        XCTAssertEqual(DeviceWire.displayName("  " + short + " b"), short)
        var packet = PairPacket(v: 1, id: UUID().uuidString.lowercased(), name: limit, port: 45874)
        XCTAssertNoThrow(try packet.peer(host: "127.0.0.1", excluding: ""))
        packet.name = limit + "x"
        XCTAssertThrowsError(try packet.peer(host: "127.0.0.1", excluding: ""))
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
        let node = DeviceNode(id: UUID().uuidString.lowercased(), name: "Client", inbox: repository)
        defer { node.stop(); accepted?.cancel(); listener.cancel() }
        await fulfillment(of: [ready], timeout: 3)
        let peer = DevicePeer(id: UUID().uuidString.lowercased(), name: "Silent", host: "127.0.0.1", port: Int(try XCTUnwrap(listener.port).rawValue))
        try await node.start(port: 0)
        node.restore(peer, key: DeviceWire.randomKey())
        let start = ProcessInfo.processInfo.systemUptime
        do { try await node.send(peer.id); XCTFail() } catch {}
        XCTAssertNotNil(accepted)
        XCTAssertEqual(ProcessInfo.processInfo.systemUptime - start, 10, accuracy: 1)
    }

    func testValidation() throws {
        for name in ["", "..", "../escape", "a\\b", "CON.txt", "LPT9", "a:", "x.", "x ", "a\0b"] { XCTAssertThrowsError(try DeviceWire.validateName(name)) }
        XCTAssertNoThrow(try DeviceWire.validateName("árvíztűrő.txt"))
        XCTAssertTrue(DeviceWire.localAddress("192.168.1.20")); XCTAssertFalse(DeviceWire.localAddress("8.8.8.8"))
        XCTAssertTrue(DeviceWire.localAddress("100.64.0.1")); XCTAssertTrue(DeviceWire.localAddress("100.127.255.254")); XCTAssertFalse(DeviceWire.localAddress("100.128.0.1"))
        XCTAssertEqual(DeviceWire.address("100.64.5.1")?.port, 45874)
        XCTAssertEqual(DeviceWire.address("192.168.1.1:1234")?.port, 1234)
        for bad in ["8.8.8.8", "10.0.0.1:", "10.0.0.1:0", "10.0.0.1:65536", "host"] { XCTAssertNil(DeviceWire.address(bad)) }
    }
    func testReceiverShutdownUnlinksOpenPartsAndPreventsNewOnes() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let disk = DeviceDisk(), part = root.appendingPathComponent("unfinished.part")
        let file = try await disk.prepare(part)
        try await disk.append(Data(repeating: 1, count: 1024), to: file)
        disk.stop()
        XCTAssertFalse(FileManager.default.fileExists(atPath: part.path))
        do { _ = try await disk.prepare(root.appendingPathComponent("late.part")); XCTFail("Stopped receiver must not create parts") } catch { }
        await disk.discard(file, part: part)
    }
    func testCausalSyncFixturesRecoveryAndClipboardReplay() throws {
        let fixtures = try JSONDecoder().decode([String: NoteRevision].self, from: Data(contentsOf: repository.appendingPathComponent("tests/fixtures/devices/sync-v1.json")))
        let base = fixtures["base"]!, windows = fixtures["windows"]!, mac = fixtures["mac"]!, deletion = fixtures["resolvedDeletion"]!
        let conflicts = try DeviceSync.merge([base, windows], [mac])
        XCTAssertEqual(Set(conflicts.map(\.text)), Set(["Edited on Windows", "Edited on Mac"]))
        XCTAssertEqual(try DeviceSync.merge(conflicts, conflicts), conflicts)
        XCTAssertEqual(try DeviceSync.merge(conflicts, [deletion]), [deletion])
        XCTAssertEqual(try DeviceSync.merge([deletion], [base, windows, mac]), [deletion])
        let state = DeviceSync(deviceID: "00000000-0000-0000-0000-000000000001", journal: SyncJournal(notes: conflicts, activeClock: windows.clock))
        try state.editNote("Continue locally"); XCTAssertEqual(state.journal.notes.count, 2)
        try state.editNote("Chosen resolution", resolveAll: true); XCTAssertEqual(state.journal.notes.count, 1)
        try state.copyText("Sensitive clipboard example")
        XCTAssertNil(try state.receiveClipboard(state.clipboard))
        let bytes = try JSONEncoder().encode(state.journal)
        XCTAssertFalse(String(decoding: bytes, as: UTF8.self).contains("Sensitive clipboard example"))
        let restored = DeviceSync(deviceID: state.deviceID, journal: try JSONDecoder().decode(SyncJournal.self, from: bytes))
        XCTAssertNil(try restored.receiveClipboard(state.clipboard))
        try restored.reconcileEditor("Different note file after a crash")
        XCTAssertEqual(restored.journal.notes.count, 2)
        XCTAssertTrue(restored.journal.notes.contains { $0.text == "Chosen resolution" })
    }
    @MainActor func testNativeSyncCoordinatorAndRestart() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: root) }
        let oldDiagnostics = Runtime.diagnostics; Runtime.diagnostics = false
        defer { Runtime.diagnostics = oldDiagnostics }
        let localID = "00000000-0000-0000-0000-000000000001", remoteID = "00000000-0000-0000-0000-000000000002"
        let registries = ModuleRegistries(), context = ModuleContext(settings: .init(directory: root), registries: registries, shell: nil)
        let policy = DevicePeer(id: remoteID, name: "Other computer", host: "127.0.0.1", port: 45874, syncNotes: true, syncClipboard: true)
        var localNote = "Existing local note", clipboardWrites = 0, clipboardBusy = true
        var noteSource: SharedTextSource!, clipboardSource: SharedTextSource!
        noteSource = SharedTextSource(id: "note", order: 10, read: { localNote }, apply: { text in localNote = text; noteSource.changed?(text) })
        clipboardSource = SharedTextSource(id: "clipboard", order: 20, read: { nil }, apply: { text in
            if clipboardBusy { clipboardBusy = false; throw DeviceError.unavailable }
            clipboardWrites += 1; clipboardSource.changed?(text)
        })
        let runtime = DeviceSyncRuntime(context: context, deviceID: localID, peers: { [policy] }, node: { nil })
        XCTAssertFalse(runtime.notesOn || runtime.clipsOn)
        registries.sharedText.register(noteSource)
        XCTAssertTrue(runtime.notesOn); XCTAssertFalse(runtime.clipsOn)
        registries.sharedText.register(clipboardSource)
        XCTAssertTrue(runtime.clipsOn)
        for _ in 0..<200 where !runtime.isReady { try await Task.sleep(nanoseconds: 10_000_000) }
        XCTAssertTrue(runtime.isReady)
        let remote = DeviceSync(deviceID: remoteID); try remote.editNote("Other computer note")
        let incoming = SyncBundle(notesEnabled: true, clipboardEnabled: true, notes: remote.journal.notes,
                                  clipboard: ClipboardRevision(counter: 5, author: remoteID, text: "Private incoming clipboard"))
        let payload = try JSONEncoder().encode(incoming)
        do { _ = try await runtime.exchange(remoteID, input: payload); XCTFail("Failed clipboard write must leave the revision retryable") } catch { }
        XCTAssertEqual(clipboardWrites, 0)
        _ = try await runtime.exchange(remoteID, input: payload)
        XCTAssertEqual(runtime.conflicts.count, 2); XCTAssertEqual(localNote, "Existing local note"); XCTAssertEqual(clipboardWrites, 1)
        _ = try await runtime.exchange(remoteID, input: payload); XCTAssertEqual(clipboardWrites, 1)
        runtime.resolve(try XCTUnwrap(runtime.conflicts.first { $0.text == "Other computer note" }).id)
        XCTAssertEqual(localNote, "Other computer note"); XCTAssertTrue(runtime.conflicts.isEmpty)
        runtime.stop()
        let saved = try String(contentsOf: root.appendingPathComponent("devices-sync.json"), encoding: .utf8)
        XCTAssertFalse(saved.contains("Private incoming clipboard"))
        let restored = DeviceSyncRuntime(context: context, deviceID: localID, peers: { [policy] }, node: { nil })
        defer { restored.stop() }
        for _ in 0..<200 where !restored.isReady { try await Task.sleep(nanoseconds: 10_000_000) }
        XCTAssertTrue(restored.isReady)
        _ = try await restored.exchange(remoteID, input: payload)
        XCTAssertEqual(clipboardWrites, 1); XCTAssertTrue(restored.conflicts.isEmpty)
    }
    @MainActor func testPairingRateLimitAndCorruptJournalPreservation() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        let host = DeviceNode(id: UUID().uuidString.lowercased(), name: "Limited host", inbox: root)
        let joining = DeviceNode(id: UUID().uuidString.lowercased(), name: "Joining", inbox: root)
        defer { host.stop(); joining.stop(); try? FileManager.default.removeItem(at: root) }
        host.persist = { _, _ in true }; joining.persist = { _, _ in true }
        try await host.start(port: 0); try await joining.start(port: 0)
        joining.addMode(true)
        let probe = DeviceSocket(NWConnection(host: "127.0.0.1", port: NWEndpoint.Port(rawValue: UInt16(host.port))!, using: .tcp), timeout: 2)
        defer { probe.close() }
        let initial = PairPacket(v: 1, id: joining.id, pair: true, name: joining.name, port: joining.port, commit: DeviceWire.randomKey())
        try await probe.writePacket(initial.encoded())
        do { _ = try await probe.read(1); XCTFail("Listener answered outside add mode") } catch {}
        host.addMode(true)
        var shown = 0
        joining.showingCode = { [weak joining] _, _ in shown += 1; joining?.cancelPairing() }
        for _ in 0..<6 {
            do { try await joining.pair(target(host)); XCTFail() } catch {}
            try await settle(joining, host)
        }
        XCTAssertEqual(shown, 5)
        XCTAssertTrue(host.devices.isEmpty)
        let oldDiagnostics = Runtime.diagnostics; Runtime.diagnostics = false
        defer { Runtime.diagnostics = oldDiagnostics }
        let path = root.appendingPathComponent("devices-sync.json"), original = Data("{not valid JSON".utf8)
        try original.write(to: path)
        let runtime = DeviceSyncRuntime(context: ModuleContext(settings: .init(directory: root), registries: ModuleRegistries(), shell: nil),
                                        deviceID: host.id, peers: { [] }, node: { nil })
        for _ in 0..<200 where !runtime.status.contains("could not be read") { try await Task.sleep(nanoseconds: 10_000_000) }
        XCTAssertFalse(runtime.isReady); XCTAssertTrue(runtime.status.contains("could not be read")); runtime.stop()
        XCTAssertEqual(try Data(contentsOf: path), original)
    }
    @MainActor func testNativePairTextFilesPermissionsAndRevocation() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let a = DeviceNode(id: UUID().uuidString.lowercased(), name: "Mac A", inbox: root.appendingPathComponent("a"))
        let b = DeviceNode(id: UUID().uuidString.lowercased(), name: "Mac B", inbox: root.appendingPathComponent("b"))
        defer { a.stop(); b.stop(); try? FileManager.default.removeItem(at: root) }
        a.persist = { _, _ in true }; b.persist = { _, _ in true }
        try await a.start(port: 0); try await b.start(port: 0)
        try await match(a, b)
        var textReceived = false
        b.acceptText = { _, text in textReceived = text == "Mac to Mac 👋"; return true }
        try await a.send(b.id, text: "Mac to Mac 👋"); try await b.send(a.id, text: "Reverse")
        XCTAssertTrue(textReceived)
        XCTAssertTrue(try FileManager.default.contentsOfDirectory(atPath: a.inbox.path).first?.hasSuffix(".txt") == true)
        let payload = root.appendingPathComponent("payload.bin"), data = Data(repeating: 123, count: DeviceWire.chunk * 3 + 17)
        try data.write(to: payload)
        async let first: Void = a.send(b.id, file: payload)
        async let second: Void = a.send(b.id, file: payload)
        _ = try await (first, second)
        let received = try FileManager.default.contentsOfDirectory(at: b.inbox, includingPropertiesForKeys: nil)
        let files = received
        XCTAssertEqual(Set(files.map(\.lastPathComponent)), ["payload.bin", "payload (2).bin"])
        XCTAssertEqual(files.count, 2); for file in files { XCTAssertEqual(try Data(contentsOf: file), data) }
        try Data().write(to: payload); try await b.send(a.id, file: payload)
        a.setReceive(b.id, false)
        do { try await b.send(a.id, text: "blocked"); XCTFail("Receiving should be off") } catch { }
        a.setReceive(b.id, true); a.remove(b.id)
        do { try await b.send(a.id, text: "revoked"); XCTFail("Peer should be revoked") } catch { }
        try await match(a, b)
    }
    private func line(_ pipe: Pipe) async throws -> String {
        var line = Data()
        while line.count < 4096 {
            guard let next = try pipe.fileHandleForReading.read(upToCount: 1), !next.isEmpty else { throw DeviceError.disconnected }
            if next == Data([10]) { return String(decoding: line, as: UTF8.self) }; line.append(next)
        }
        throw DeviceError.invalid
    }
    @MainActor func testWindowsTransportInteroperability() async throws {
        guard let executable = ProcessInfo.processInfo.environment["QNOTCH_DEVICE_TEST_DLL"] else {
            throw XCTSkip("Set QNOTCH_DEVICE_TEST_DLL to the built .NET device test harness for native/.NET interoperability checks.")
        }
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let native = DeviceNode(id: UUID().uuidString.lowercased(), name: "Mac", inbox: root.appendingPathComponent("mac"))
        native.persist = { _, _ in true }
        let process = Process(), pipe = Pipe()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/env")
        process.arguments = ["dotnet", executable, "--pair-host", root.appendingPathComponent("dotnet").path]
        process.standardOutput = pipe; process.standardError = FileHandle.standardError
        try process.run()
        defer { native.stop(); if process.isRunning { process.terminate(); process.waitUntilExit() }; try? FileManager.default.removeItem(at: root) }
        let portLine = try await line(pipe)
        guard portLine.hasPrefix("PORT "), let port = Int(portLine.dropFirst(5)) else { throw DeviceError.invalid }
        try await native.start(port: 0); native.addMode(true)
        var shown = ""
        native.showingCode = { [weak native] _, code in shown = code; native?.confirm() }
        try await native.pair(DevicePeer(id: "", name: "Host", host: "127.0.0.1", port: port))
        let remote = try await line(pipe)
        XCTAssertTrue(remote == "CODE " + shown)
        let echoed = expectation(description: "Windows transport returns text and file to native Mac")
        echoed.expectedFulfillmentCount = 2
        native.received = { _, _ in echoed.fulfill() }
        try await native.send(native.devices[0].id, text: "Mac → Windows → Mac 👋")
        let sync = DeviceSync(deviceID: native.id)
        try sync.editNote(String(repeating: "a", count: DeviceWire.chunk + 50)); try sync.copyText("Native clipboard")
        let syncBytes = try await native.synchronize(native.devices[0].id, payload: JSONEncoder().encode(sync.bundle(notes: true, clips: true)))
        let synced = try JSONDecoder().decode(SyncBundle.self, from: syncBytes)
        XCTAssertEqual(try sync.receiveNotes(synced.notes), "Windows read the native note")
        XCTAssertEqual(try sync.receiveClipboard(synced.clipboard), "Windows clipboard reply")
        let file = root.appendingPathComponent("cross-platform.bin"), data = Data(repeating: 42, count: DeviceWire.chunk * 2 + 23)
        try data.write(to: file); try await native.send(native.devices[0].id, file: file)
        await fulfillment(of: [echoed], timeout: 20)
        let paths = try FileManager.default.contentsOfDirectory(at: native.inbox, includingPropertiesForKeys: nil)
        XCTAssertTrue(try paths.contains { try Data(contentsOf: $0) == data })
        XCTAssertTrue(paths.contains { (try? String(contentsOf: $0, encoding: .utf8)) == "Mac → Windows → Mac 👋" })
    }
    @MainActor func testWindowsClientAddsNativeMacHost() async throws {
        guard let executable = ProcessInfo.processInfo.environment["QNOTCH_DEVICE_TEST_DLL"] else { throw XCTSkip("Set QNOTCH_DEVICE_TEST_DLL for native/.NET interoperability checks.") }
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        let native = DeviceNode(id: UUID().uuidString.lowercased(), name: "Mac host", inbox: root.appendingPathComponent("inbox"))
        native.persist = { _, _ in true }
        let file = root.appendingPathComponent("windows-client.bin"), data = Data(repeating: 81, count: DeviceWire.chunk + 29)
        try data.write(to: file); try await native.start(port: 0)
        let process = Process()
        defer { native.stop(); if process.isRunning { process.terminate(); process.waitUntilExit() }; try? FileManager.default.removeItem(at: root) }
        process.executableURL = URL(fileURLWithPath: "/usr/bin/env")
        let pipe = Pipe()
        process.standardOutput = pipe
        var shown = ""
        native.addMode(true)
        native.showingCode = { [weak native] _, code in shown = code; native?.confirm() }
        process.arguments = ["dotnet", executable, "--pair-join", String(native.port), file.path]
        let exit: Int32 = try await withCheckedThrowingContinuation { continuation in
            process.terminationHandler = { child in continuation.resume(returning: child.terminationStatus) }
            do { try process.run() } catch { continuation.resume(throwing: error) }
        }
        XCTAssertEqual(exit, 0)
        let remote = try await line(pipe)
        XCTAssertTrue(remote == "CODE " + shown && !shown.isEmpty)
        let paths = try FileManager.default.contentsOfDirectory(at: native.inbox, includingPropertiesForKeys: nil)
        XCTAssertEqual(paths.count, 2)
        XCTAssertTrue(try paths.contains { try Data(contentsOf: $0) == data })
        XCTAssertTrue(paths.contains { (try? String(contentsOf: $0, encoding: .utf8)) == "Windows → Mac 👋" })
    }
}
