import XCTest
@testable import QNotchMacCore
@testable import QNotchMac

/// The adapter's `stream --micros` lines (spec/media.md): full payloads, diffs, artwork, durations
/// and commands.
final class MediaRemoteAdapterTests: XCTestCase {
    private func line(_ text: String) throws -> (diff: Bool, payload: [String: Any]) {
        try XCTUnwrap(MediaRemoteAdapter.parse(line: Data(text.utf8)))
    }

    private let full = #"{"type":"data","diff":false,"payload":{"bundleIdentifier":"com.apple.WebKit.GPU","parentApplicationBundleIdentifier":"com.apple.Safari","title":"Lo-fi beats","artist":"Chill Channel","album":"","playing":true,"durationMicros":215000000,"elapsedTimeMicros":12500000,"timestampEpochMicros":1000000000,"uniqueIdentifier":77,"supportedCommands":[{"id":0,"enabled":true},{"id":1,"enabled":true},{"id":2,"enabled":true},{"id":24,"enabled":true},{"id":4,"enabled":false}]}}"#

    func testFullPayloadBecomesASession() throws {
        var state: [String: Any] = [:]
        let parsed = try line(full)
        XCTAssertFalse(parsed.diff)
        MediaRemoteAdapter.merge(&state, diff: parsed.diff, payload: parsed.payload)
        XCTAssertEqual(MediaRemoteAdapter.appIdentifier(state), "com.apple.Safari") // the parent app, not WebKit's helper
        let now = Date(timeIntervalSince1970: 1010)
        let session = try XCTUnwrap(MediaRemoteAdapter.session(from: state, appName: "Safari", now: now))
        XCTAssertNil(session.source)
        XCTAssertEqual(session.title, "Lo-fi beats")
        XCTAssertEqual(session.subtitle, "Chill Channel")
        XCTAssertEqual(session.app, "com.apple.Safari")
        XCTAssertEqual(session.duration, 215)
        XCTAssertEqual(session.trackID, "77")
        XCTAssertEqual(try XCTUnwrap(session.position(at: now)), 22.5, accuracy: 0.001) // 12.5 s at t=1000, playing for 10 s
        XCTAssertEqual(session.controls, [.playPause, .seek]) // next is listed but disabled; previous is missing
        XCTAssertEqual(session.commands, [0, 1, 2, 24])
    }

    func testDiffUpdatesAndNullRemoves() throws {
        var state: [String: Any] = [:]
        var parsed = try line(full)
        MediaRemoteAdapter.merge(&state, diff: parsed.diff, payload: parsed.payload)
        parsed = try line(#"{"type":"data","diff":true,"payload":{"playing":false,"artist":null,"elapsedTimeMicros":30000000}}"#)
        XCTAssertTrue(parsed.diff)
        MediaRemoteAdapter.merge(&state, diff: parsed.diff, payload: parsed.payload)
        let session = try XCTUnwrap(MediaRemoteAdapter.session(from: state, appName: "Safari", now: Date(timeIntervalSince1970: 2000)))
        XCTAssertFalse(session.playing)
        XCTAssertEqual(session.artist, "")
        XCTAssertEqual(session.subtitle, "Safari") // no artist: the app name
        XCTAssertEqual(session.position(at: Date(timeIntervalSince1970: 2000)), 30) // paused: no interpolation
        XCTAssertEqual(session.title, "Lo-fi beats") // kept from the full payload
        XCTAssertNil(state["artist"])
    }

    func testAFullPayloadReplacesTheState() throws {
        var state: [String: Any] = [:]
        MediaRemoteAdapter.merge(&state, diff: false, payload: try line(full).payload)
        let next = try line(#"{"type":"data","diff":false,"payload":{"bundleIdentifier":"com.spotify.client","title":"Song","playing":true}}"#)
        MediaRemoteAdapter.merge(&state, diff: next.diff, payload: next.payload)
        XCTAssertNil(state["artist"])
        XCTAssertNil(state["parentApplicationBundleIdentifier"])
        XCTAssertEqual(MediaRemoteAdapter.appIdentifier(state), "com.spotify.client")
        let session = try XCTUnwrap(MediaRemoteAdapter.session(from: state, appName: "Spotify"))
        XCTAssertEqual(session.controls, .all) // no command list: every control stays enabled
        XCTAssertEqual(session.trackID, "com.spotify.client|Song|")
    }

    func testEmptyPayloadMeansNothingPlays() throws {
        var state: [String: Any] = ["title": "Old"]
        let parsed = try line(#"{"type":"data","diff":false,"payload":{}}"#)
        MediaRemoteAdapter.merge(&state, diff: parsed.diff, payload: parsed.payload)
        XCTAssertTrue(state.isEmpty)
        XCTAssertNil(MediaRemoteAdapter.session(from: state, appName: ""))
        XCTAssertNil(MediaRemoteAdapter.session(from: ["title": "", "bundleIdentifier": "a"], appName: "")) // no title
    }

    func testAPlayerWithoutABundleStillShows() throws {
        // A command-line player has a process but no bundle identifier.
        let session = try XCTUnwrap(MediaRemoteAdapter.session(from: ["title": "x", "processIdentifier": 42, "playing": true], appName: ""))
        XCTAssertEqual(session.app, "")
        XCTAssertEqual(session.subtitle, "")
    }

    func testPositionAdvancesAtThePlaybackRate() throws {
        let start = Date(timeIntervalSince1970: 1000)
        let state: [String: Any] = ["title": "Podcast", "bundleIdentifier": "com.apple.podcasts", "playing": true, "playbackRate": 2,
                                    "durationMicros": 3_600_000_000, "elapsedTimeMicros": 60_000_000, "timestampEpochMicros": 1_000_000_000]
        let session = try XCTUnwrap(MediaRemoteAdapter.session(from: state, appName: "Podcasts", now: start))
        XCTAssertEqual(try XCTUnwrap(session.position(at: start.addingTimeInterval(30))), 120, accuracy: 0.001)
        var paused = state
        paused["playing"] = false
        paused["playbackRate"] = 0 // a paused item reports rate 0: the position holds
        XCTAssertEqual(MediaRemoteAdapter.session(from: paused, appName: "")?.position(at: start.addingTimeInterval(30)), 60)
    }

    func testNullOrMalformedLinesAreIgnored() {
        XCTAssertNil(MediaRemoteAdapter.parse(line: Data("null".utf8)))
        XCTAssertNil(MediaRemoteAdapter.parse(line: Data(#"{"type":"data","diff":false,"payload":null}"#.utf8)))
        XCTAssertNil(MediaRemoteAdapter.parse(line: Data(#"{"type":"other","payload":{}}"#.utf8)))
        XCTAssertNil(MediaRemoteAdapter.parse(line: Data("{not json".utf8)))
        XCTAssertNil(MediaRemoteAdapter.parse(line: Data()))
    }

    func testMissingOrUnusableDurationHasNoTimeline() throws {
        // The adapter drops infinite values (a live stream) from its JSON; zero or a missing key mean no length too.
        for payload: [String: Any] in [["title": "Live", "bundleIdentifier": "b", "playing": true],
                                       ["title": "Live", "bundleIdentifier": "b", "playing": true, "durationMicros": 0],
                                       ["title": "Live", "bundleIdentifier": "b", "playing": true, "durationMicros": Double.infinity],
                                       ["title": "Live", "bundleIdentifier": "b", "playing": true, "durationMicros": NSNull()]] {
            var state: [String: Any] = [:]
            MediaRemoteAdapter.merge(&state, diff: false, payload: payload)
            let session = try XCTUnwrap(MediaRemoteAdapter.session(from: state, appName: "B"))
            XCTAssertNil(session.duration)
            XCTAssertNil(session.position(at: Date()))
        }
    }

    func testBase64Artwork() throws {
        let bytes = Data([0x89, 0x50, 0x4E, 0x47, 0x00, 0xFF])
        let parsed = try line(#"{"type":"data","diff":true,"payload":{"artworkData":"\#(bytes.base64EncodedString())","artworkMimeType":"image/png"}}"#)
        var state: [String: Any] = [:]
        MediaRemoteAdapter.merge(&state, diff: parsed.diff, payload: parsed.payload)
        XCTAssertEqual(MediaRemoteAdapter.artwork(from: state), bytes)
        MediaRemoteAdapter.merge(&state, diff: true, payload: ["artworkData": NSNull()])
        XCTAssertNil(MediaRemoteAdapter.artwork(from: state))
        XCTAssertNil(MediaRemoteAdapter.artwork(from: ["artworkData": "%%%"]))
    }

    func testLinesSplitAcrossReads() {
        var buffer = Data(#"{"a":1}"#.utf8) + Data("\n{\"b\"".utf8)
        XCTAssertEqual(MediaRemoteAdapter.lines(&buffer).map { String(decoding: $0, as: UTF8.self) }, [#"{"a":1}"#])
        buffer.append(Data(":2}\n".utf8))
        XCTAssertEqual(MediaRemoteAdapter.lines(&buffer).map { String(decoding: $0, as: UTF8.self) }, [#"{"b":2}"#])
        XCTAssertTrue(buffer.isEmpty)
    }

    func testPlayPauseNeedsTheMatchingCommand() {
        let pauseOnly: [[String: Any]] = [["id": 1, "enabled": true]]
        XCTAssertEqual(MediaRemoteAdapter.controls(pauseOnly, playing: true), [.playPause])
        XCTAssertEqual(MediaRemoteAdapter.controls(pauseOnly, playing: false), [])
        XCTAssertEqual(MediaRemoteAdapter.controls([["id": 5, "enabled": true], ["id": 4]], playing: false), [.previous]) // no `enabled`: disabled, as `send` treats it
        XCTAssertEqual(MediaRemoteAdapter.enabledCommands([["id": 1, "enabled": true], ["id": 2, "enabled": false], ["id": 4]]), [1])
    }

    func testGuardPID() {
        XCTAssertEqual(MediaRemoteAdapter.guardPID(Data("pid 4242".utf8)), 4242)
        XCTAssertNil(MediaRemoteAdapter.guardPID(Data("pid x".utf8)))
        XCTAssertNil(MediaRemoteAdapter.guardPID(Data(#"{"type":"data"}"#.utf8)))
        XCTAssertNil(MediaRemoteAdapter.parse(line: Data("pid 4242".utf8))) // never read as a payload
    }

    func testExitPolicy() {
        XCTAssertEqual(MediaRemoteAdapter.exit(status: 0, signaled: false, requested: true, retries: 0), .stopped)
        XCTAssertEqual(MediaRemoteAdapter.exit(status: 1, signaled: false, requested: false, retries: 0), .fatal) // the adapter's own error
        XCTAssertEqual(MediaRemoteAdapter.exit(status: 0, signaled: false, requested: false, retries: 0), .retry(after: 5)) // ended on its own
        XCTAssertEqual(MediaRemoteAdapter.exit(status: 139, signaled: true, requested: false, retries: 0), .retry(after: 5))
        XCTAssertEqual(MediaRemoteAdapter.exit(status: 139, signaled: true, requested: false, retries: 1), .retry(after: 30))
        XCTAssertEqual(MediaRemoteAdapter.exit(status: 139, signaled: true, requested: false, retries: 2), .fatal)
    }
}

/// A drag reports every step; the adapter process sends only the latest waiting position.
final class MediaAdapterSeekTests: XCTestCase {
    func testSeeksDuringADragAreCoalesced() throws {
        let (process, log, folder) = try fakeAdapter()
        defer { try? FileManager.default.removeItem(at: folder) }
        for second in 1...40 { process.seek(to: Double(second)) }
        let finished = expectation(description: "seeks ran")
        process.run(["send", "2"]) { _ in finished.fulfill() } // queued behind the seeks
        wait(for: [finished], timeout: 10)
        let calls = try String(contentsOf: log, encoding: .utf8).split(separator: "\n")
        XCTAssertLessThanOrEqual(calls.filter { $0.hasPrefix("seek") }.count, 2, "\(calls)")
        XCTAssertEqual(calls.filter { $0.hasPrefix("seek") }.last, "seek 40000000")
        XCTAssertEqual(calls.last, "send 2")
    }

    func testASeekAfterACommandRunsAfterIt() throws {
        let (process, log, folder) = try fakeAdapter()
        defer { try? FileManager.default.removeItem(at: folder) }
        process.run(["send", "4"]) // occupies the queue while the rest is asked for
        process.seek(to: 10)
        process.send(.togglePlayPause, force: true)
        process.seek(to: 50)
        let finished = expectation(description: "commands ran")
        process.run(["send", "5"]) { _ in finished.fulfill() }
        wait(for: [finished], timeout: 10)
        XCTAssertEqual(try String(contentsOf: log, encoding: .utf8).split(separator: "\n"),
                       ["send 4", "seek 10000000", "send --force 2", "seek 50000000", "send 5"])
    }

    /// A stand-in for mediaremote-adapter.pl that logs its command and takes a while, like loading MediaRemote.
    private func fakeAdapter() throws -> (MediaAdapterProcess, URL, URL) {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let script = folder.appendingPathComponent("adapter.pl")
        try #"open(my $f, '>>', $ARGV[0] . '/calls.log'); print $f "@ARGV[2..$#ARGV]\n"; close($f); select(undef, undef, undef, 0.3);"#
            .write(to: script, atomically: true, encoding: .utf8)
        let process = MediaAdapterProcess(paths: .init(script: script, framework: folder, testClient: folder.appendingPathComponent("client")))
        return (process, folder.appendingPathComponent("calls.log"), folder)
    }
}
