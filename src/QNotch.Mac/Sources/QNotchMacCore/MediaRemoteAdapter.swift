import Foundation

/// The bundled MediaRemote adapter's protocol (spec/media.md): `stream --micros` prints one JSON
/// object per line, `{"type":"data","diff":Bool,"payload":{…}}`. A full payload replaces the state,
/// a diff updates it, and a key set to null in a diff is removed. This type only parses and merges;
/// the Media module owns the process.
public enum MediaRemoteAdapter {
    /// MediaRemote command ids (MRCommand) used with `send`, and the one seeking needs.
    public enum Command: Int {
        case play = 0, pause = 1, togglePlayPause = 2, nextTrack = 4, previousTrack = 5, changePlaybackPosition = 24
    }

    /// One `data` line. Nil for blank lines, other types or anything that is not this shape.
    public static func parse(line: Data) -> (diff: Bool, payload: [String: Any])? {
        guard !line.isEmpty, let object = try? JSONSerialization.jsonObject(with: line) as? [String: Any],
              object["type"] as? String == "data", let payload = object["payload"] as? [String: Any] else { return nil }
        return (object["diff"] as? Bool ?? false, payload)
    }

    /// QNotch's `/bin/sh` guard prints `pid <perl>` before the stream starts.
    public static func guardPID(_ line: Data) -> pid_t? {
        let text = String(decoding: line, as: UTF8.self)
        guard text.hasPrefix("pid "), let pid = Int32(text.dropFirst(4)), pid > 0 else { return nil }
        return pid
    }

    /// Applies a line to the merged state.
    public static func merge(_ state: inout [String: Any], diff: Bool, payload: [String: Any]) {
        if !diff { state = payload.filter { !($0.value is NSNull) }; return }
        for (key, value) in payload {
            if value is NSNull { state[key] = nil } else { state[key] = value }
        }
    }

    /// The app to name and show: the parent app when a helper process plays (Safari plays through
    /// `com.apple.WebKit.GPU`), otherwise the playing process.
    public static func appIdentifier(_ state: [String: Any]) -> String? {
        let parent = state["parentApplicationBundleIdentifier"] as? String
        return (parent?.isEmpty == false ? parent : nil) ?? (state["bundleIdentifier"] as? String)
    }

    /// Nil when nothing plays (no title). A player without a bundle identifier, such as a command-line
    /// one, still shows, with no app name.
    public static func session(from state: [String: Any], appName: String, now: Date = Date()) -> NowPlaying? {
        guard let title = state["title"] as? String, !title.isEmpty else { return nil }
        let app = appIdentifier(state) ?? ""
        func seconds(_ key: String) -> Double? {
            guard let micros = (state[key] as? NSNumber)?.doubleValue, micros.isFinite else { return nil }
            return micros / 1_000_000
        }
        let duration = seconds("durationMicros").flatMap { $0 > 0 ? $0 : nil }
        let timestamp = seconds("timestampEpochMicros").map { Date(timeIntervalSince1970: $0) }
        let artist = state["artist"] as? String ?? ""
        let id = (state["uniqueIdentifier"] as? NSNumber)?.stringValue ?? (state["contentItemIdentifier"] as? String)
            ?? "\(app)|\(title)|\(artist)"
        var session = NowPlaying(source: nil, title: title, artist: artist, album: state["album"] as? String ?? "",
                                 playing: (state["playing"] as? Bool) ?? false, duration: duration,
                                 position: seconds("elapsedTimeMicros"), positionAt: min(timestamp ?? now, now), trackID: id)
        session.app = app
        session.appName = appName
        if let rate = (state["playbackRate"] as? NSNumber)?.doubleValue, rate.isFinite, rate > 0 { session.rate = rate }
        session.commands = enabledCommands(state["supportedCommands"])
        session.controls = controls(state["supportedCommands"], playing: session.playing)
        return session
    }

    /// The enabled command ids. A command without `enabled` counts as disabled, as `send` treats it.
    public static func enabledCommands(_ value: Any?) -> Set<Int> {
        var enabled = Set<Int>()
        for command in value as? [[String: Any]] ?? [] {
            guard let id = (command["id"] as? NSNumber)?.intValue, (command["enabled"] as? Bool) == true else { continue }
            enabled.insert(id)
        }
        return enabled
    }

    /// The controls the session accepts. A session that lists no commands keeps every control; its
    /// commands are sent with `--force`, since `send` refuses what the list leaves out.
    public static func controls(_ value: Any?, playing: Bool) -> NowPlaying.Controls {
        guard let list = value as? [[String: Any]], !list.isEmpty else { return .all }
        let enabled = enabledCommands(list)
        var controls: NowPlaying.Controls = []
        if enabled.contains(Command.togglePlayPause.rawValue) || enabled.contains((playing ? Command.pause : Command.play).rawValue) { controls.insert(.playPause) }
        if enabled.contains(Command.previousTrack.rawValue) { controls.insert(.previous) }
        if enabled.contains(Command.nextTrack.rawValue) { controls.insert(.next) }
        if enabled.contains(Command.changePlaybackPosition.rawValue) { controls.insert(.seek) }
        return controls
    }

    /// The artwork bytes from base64, when the state has them (nothing decodable counts as none).
    public static func artwork(from state: [String: Any]) -> Data? {
        (state["artworkData"] as? String).flatMap { Data(base64Encoded: $0, options: .ignoreUnknownCharacters) }.flatMap { $0.isEmpty ? nil : $0 }
    }

    /// Splits a growing buffer into complete lines; the rest stays in the buffer.
    public static func lines(_ buffer: inout Data) -> [Data] {
        var lines: [Data] = []
        while let end = buffer.firstIndex(of: 0x0A) {
            lines.append(buffer.subdata(in: buffer.startIndex..<end))
            buffer.removeSubrange(buffer.startIndex...end)
        }
        return lines
    }

    /// What to do when `stream` ends (spec/media.md, Falling back). The adapter's own errors exit
    /// with status 1 and must not be retried; anything else (a crash, a signal) is retried twice.
    public enum Exit: Equatable { case stopped, fatal, retry(after: TimeInterval) }
    public static let retryDelays: [TimeInterval] = [5, 30]
    public static func exit(status: Int32, signaled: Bool, requested: Bool, retries: Int) -> Exit {
        if requested { return .stopped }
        if !signaled, status != 0 { return .fatal }
        return retries < retryDelays.count ? .retry(after: retryDelays[retries]) : .fatal
    }
}
