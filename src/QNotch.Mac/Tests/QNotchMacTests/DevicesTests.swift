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
    func testValidationAndInvitation() throws {
        for name in ["", "..", "../escape", "a\\b", "CON.txt", "LPT9", "a:", "x.", "x ", "a\0b"] { XCTAssertThrowsError(try DeviceWire.validateName(name)) }
        XCTAssertNoThrow(try DeviceWire.validateName("árvíztűrő.txt"))
        XCTAssertTrue(DeviceWire.localAddress("192.168.1.20")); XCTAssertFalse(DeviceWire.localAddress("8.8.8.8"))
        XCTAssertTrue(DeviceWire.localAddress("100.64.0.1")); XCTAssertTrue(DeviceWire.localAddress("100.127.255.254")); XCTAssertFalse(DeviceWire.localAddress("100.128.0.1"))
        let invitation = DeviceInvitation(v: 1, id: UUID().uuidString.lowercased(), name: "Mac", host: "127.0.0.1", port: 45874,
                                          secret: DeviceWire.randomKey().base64EncodedString(), expires: Int64(Date().timeIntervalSince1970) + 300)
        XCTAssertEqual(try DeviceInvitation.parse(invitation.code).id, invitation.id)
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
        try state.copyText(" qnotch-device:temporary-secret")
        XCTAssertNil(state.bundle(notes: false, clips: true).clipboard)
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
        registries.sharedText.register(noteSource); registries.sharedText.register(clipboardSource)
        let runtime = DeviceSyncRuntime(context: context, deviceID: localID, peers: { [policy] }, node: { nil })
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
        host.approve = { _ in true }; host.persist = { _, _ in true }; joining.persist = { _, _ in true }
        try await host.start(port: 0); try await joining.start(port: 0)
        let invitation = try host.invite(host: "127.0.0.1")
        let wrong = DeviceInvitation(v: invitation.v, id: invitation.id, name: invitation.name, host: invitation.host,
                                     port: invitation.port, secret: DeviceWire.randomKey().base64EncodedString(), expires: invitation.expires)
        for _ in 0..<5 { do { try await joining.pair(wrong.code); XCTFail("Wrong pairing key must fail") } catch { } }
        do { try await joining.pair(invitation.code); XCTFail("Pairing quota must apply to subsequent attempts") } catch { }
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
        a.approve = { _ in true }; a.persist = { _, _ in true }; b.persist = { _, _ in true }
        try await a.start(port: 0); try await b.start(port: 0)
        let invite = try a.invite(host: "127.0.0.1").code
        try await b.pair(invite)
        XCTAssertEqual(a.devices.count, 1); XCTAssertEqual(b.devices.count, 1)
        try await a.send(b.id, text: "Mac to Mac 👋"); try await b.send(a.id, text: "Reverse")
        let payload = root.appendingPathComponent("payload.bin"), data = Data(repeating: 123, count: DeviceWire.chunk * 3 + 17)
        try data.write(to: payload)
        try await a.send(b.id, file: payload); try await a.send(b.id, file: payload)
        let received = try FileManager.default.contentsOfDirectory(at: b.inbox, includingPropertiesForKeys: nil)
        let files = received.filter { $0.lastPathComponent.hasSuffix("payload.bin") }
        XCTAssertEqual(files.count, 2); for file in files { XCTAssertEqual(try Data(contentsOf: file), data) }
        try Data().write(to: payload); try await b.send(a.id, file: payload)
        a.setReceive(b.id, false)
        do { try await b.send(a.id, text: "blocked"); XCTFail("Receiving should be off") } catch { }
        a.setReceive(b.id, true); a.remove(b.id)
        do { try await b.send(a.id, text: "revoked"); XCTFail("Peer should be revoked") } catch { }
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
        process.arguments = ["dotnet", executable, "--serve", root.appendingPathComponent("dotnet").path]
        process.standardOutput = pipe; process.standardError = FileHandle.standardError
        try process.run()
        defer { native.stop(); if process.isRunning { process.terminate(); process.waitUntilExit() }; try? FileManager.default.removeItem(at: root) }
        let invitation: String = try await Task { () throws -> String in
            var line = Data()
            while line.count < 4096 {
                guard let next = try pipe.fileHandleForReading.read(upToCount: 1), !next.isEmpty else { throw DeviceError.disconnected }
                if next == Data([10]) { return String(decoding: line, as: UTF8.self) }; line.append(next)
            }
            throw DeviceError.invalid
        }.value
        try await native.start(port: 0); try await native.pair(invitation)
        let echoed = expectation(description: "Windows transport returns text and file to native Mac")
        echoed.expectedFulfillmentCount = 2
        native.received = { _, _, _ in echoed.fulfill() }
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
        native.approve = { _ in true }; native.persist = { _, _ in true }
        let file = root.appendingPathComponent("windows-client.bin"), data = Data(repeating: 81, count: DeviceWire.chunk + 29)
        try data.write(to: file); try await native.start(port: 0)
        let process = Process()
        defer { native.stop(); if process.isRunning { process.terminate(); process.waitUntilExit() }; try? FileManager.default.removeItem(at: root) }
        process.executableURL = URL(fileURLWithPath: "/usr/bin/env")
        process.arguments = ["dotnet", executable, "--send", try native.invite(host: "127.0.0.1").code, file.path]
        let exit: Int32 = try await withCheckedThrowingContinuation { continuation in
            process.terminationHandler = { child in continuation.resume(returning: child.terminationStatus) }
            do { try process.run() } catch { continuation.resume(throwing: error) }
        }
        XCTAssertEqual(exit, 0)
        let paths = try FileManager.default.contentsOfDirectory(at: native.inbox, includingPropertiesForKeys: nil)
        XCTAssertEqual(paths.count, 2)
        XCTAssertTrue(try paths.contains { try Data(contentsOf: $0) == data })
        XCTAssertTrue(paths.contains { (try? String(contentsOf: $0, encoding: .utf8)) == "Windows → Mac 👋" })
    }
}
