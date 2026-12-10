import AppKit
import QNotchMacCore

/// The bundled MediaRemote adapter (spec/media.md): one long-lived `stream` child and short command
/// runs, all through Apple's `/usr/bin/perl`. The stream is event driven: its stdout is read with a
/// readability handler, and nothing polls. The child runs under a `/bin/sh` guard that reads the
/// stdin pipe QNotch holds; when QNotch quits, crashes or is killed the pipe closes and the guard
/// stops `perl`, so no process is left behind. Standard error is discarded (non-fatal by contract).
final class MediaAdapterProcess {
    struct Paths {
        let script: URL, framework: URL, testClient: URL
        static let perl = URL(fileURLWithPath: "/usr/bin/perl")

        /// Nil when anything `stream` needs is missing, so Media falls back at once. The test client
        /// only serves the rare `test` diagnosis (`canTest`).
        static func bundled(_ bundle: Bundle = .main) -> Paths? {
            let contents = bundle.bundleURL.appendingPathComponent("Contents")
            let paths = Paths(script: contents.appendingPathComponent("Resources/mediaremote-adapter.pl"),
                              framework: contents.appendingPathComponent("Frameworks/MediaRemoteAdapter.framework"),
                              testClient: contents.appendingPathComponent("Helpers/MediaRemoteAdapterTestClient"))
            let files = FileManager.default
            guard files.isExecutableFile(atPath: perl.path), files.fileExists(atPath: paths.script.path),
                  files.fileExists(atPath: paths.framework.appendingPathComponent("MediaRemoteAdapter").path) else { return nil }
            return paths
        }
        var arguments: [String] { [script.path, framework.path, testClient.path] }
        var canTest: Bool { FileManager.default.isExecutableFile(atPath: testClient.path) }
    }

    /// One merged state from the stream: the session (nil when nothing plays) and, when it changed,
    /// the decoded artwork (`.some(nil)` clears it).
    struct Update { var session: NowPlaying?; var artwork: NSImage?? }

    private let paths: Paths
    private let queue = DispatchQueue(label: "qnotch.media.adapter", qos: .userInitiated)
    /// Commands run one after another, in the order they were asked for.
    private let commands = DispatchQueue(label: "qnotch.media.adapter.commands", qos: .userInitiated)
    // Main thread.
    private var process: Process?
    private var input: FileHandle?
    private var output: FileHandle?
    private var requested = false
    private var generation = 0
    /// The stream's perl, from the guard's first line: stopped too if the guard itself dies.
    private var perl: pid_t = 0
    /// The latest seek a drag asked for, per batch: one `seek` run takes it and later steps replace
    /// it. Any other command starts a new batch, so no seek overtakes a command asked for before it.
    private let seekLock = NSLock()
    private var pendingSeeks: [Int: Double] = [:]
    private var seekBatch = 0
    // On `queue`.
    private var streamGeneration = 0
    private var buffer = Data()
    private var state: [String: Any] = [:]
    private var artworkKey: String?
    /// The last decoded tile by key: the encoded image in `state` is replaced by its key once decoded.
    private var artworkTile: (key: String, image: NSImage?)?
    /// Main thread: every merged state, then the exit (status, ended by a signal) unless `stop()` asked.
    var onUpdate: ((Update) -> Void)?
    var onExit: ((Int32, Bool) -> Void)?
    /// An app's display name from its bundle identifier; called on the adapter's queue.
    var appName: (String) -> String = { $0 }

    init(paths: Paths) { self.paths = paths }

    var running: Bool { process?.isRunning ?? false }
    /// Whether the `test` diagnosis can run (it needs the test client).
    var canTest: Bool { paths.canTest }

    func start() {
        guard process == nil else { return }
        requested = false
        generation += 1
        let generation = generation
        let guardScript = #""$@" & child=$!; echo "pid $child"; exec >/dev/null; trap 'kill -TERM "$child" 2>/dev/null' TERM; read -r _; kill -TERM "$child" 2>/dev/null; wait "$child""#
        let task = Process()
        task.executableURL = URL(fileURLWithPath: "/bin/sh")
        task.arguments = ["-c", guardScript, "qnotch-media", Paths.perl.path] + paths.arguments + ["stream", "--micros", "--debounce=100"]
        let stdin = Pipe(), stdout = Pipe()
        task.standardInput = stdin
        task.standardOutput = stdout
        task.standardError = FileHandle.nullDevice
        // Other children (Terminal's shells) must not inherit QNotch's end of the guard's pipe.
        _ = fcntl(stdin.fileHandleForWriting.fileDescriptor, F_SETFD, FD_CLOEXEC)
        _ = fcntl(stdout.fileHandleForReading.fileDescriptor, F_SETFD, FD_CLOEXEC)
        let input = stdin.fileHandleForWriting
        task.terminationHandler = { [weak self] task in
            let status = task.terminationStatus
            // The guard exits with 128 + N when a signal N ended perl; perl's own errors are 1 (or 255).
            let guardKilled = task.terminationReason == .uncaughtSignal
            let signaled = guardKilled || (129...159).contains(status)
            DispatchQueue.main.async {
                try? input.close()
                guard let self, self.process === task else { return }
                self.process = nil
                self.input = nil
                self.output?.readabilityHandler = nil
                self.output = nil
                self.generation += 1 // nothing an orphaned stream prints arrives
                // A killed guard could not stop perl. Otherwise the guard waited for perl, so its pid may be reused.
                if guardKilled, self.perl > 0 { kill(self.perl, SIGTERM) }
                self.perl = 0
                if !self.requested { self.onExit?(status, signaled) }
            }
        }
        stdout.fileHandleForReading.readabilityHandler = { [weak self] handle in
            let data = handle.availableData
            if data.isEmpty { // perl ended: closing its guard's pipe lets the guard exit with perl's status
                handle.readabilityHandler = nil
                DispatchQueue.main.async { try? input.close() }
                return
            }
            self?.queue.async { self?.consume(data, generation: generation) }
        }
        do {
            try task.run()
            process = task
            self.input = input
            output = stdout.fileHandleForReading
        } catch {
            stdout.fileHandleForReading.readabilityHandler = nil
            DispatchQueue.main.async { [weak self] in self?.onExit?(1, false) }
        }
    }

    /// Ends the stream: closing the pipe makes the guard stop `perl`. Nothing it still prints arrives.
    func stop() {
        requested = true
        generation += 1
        perl = 0
        output?.readabilityHandler = nil
        output = nil
        try? input?.close(); input = nil
        process?.terminate()
        process = nil
    }

    /// On `queue`: a new stream starts from an empty state; lines of an older one are dropped.
    private func consume(_ data: Data, generation: Int) {
        if generation < streamGeneration { return }
        if generation > streamGeneration { streamGeneration = generation; buffer = Data(); state = [:]; artworkKey = nil; artworkTile = nil }
        buffer.append(data)
        var latest: Update?
        for line in MediaRemoteAdapter.lines(&buffer) {
            if let pid = MediaRemoteAdapter.guardPID(line) {
                DispatchQueue.main.async { [weak self] in if self?.generation == generation { self?.perl = pid } }
                continue
            }
            guard let (diff, payload) = MediaRemoteAdapter.parse(line: line) else { continue }
            MediaRemoteAdapter.merge(&state, diff: diff, payload: payload)
            var update = Update(session: nil, artwork: latest?.artwork)
            let app = MediaRemoteAdapter.appIdentifier(state)
            update.session = MediaRemoteAdapter.session(from: state, appName: app.map(appName) ?? "")
            let held = state["artworkData"]
            let encoded = held as? String
            let key = update.session == nil ? nil : encoded.map { "\($0.count):\($0.prefix(64)):\($0.suffix(64))" } ?? (held as? ArtworkKey)?.key
            if key != artworkKey {
                artworkKey = key
                if let key, let tile = artworkTile, tile.key == key {
                    update.artwork = .some(tile.image)
                } else {
                    let image = key == nil ? nil : MediaRemoteAdapter.artwork(from: state).flatMap(NSImage.init(data:)).flatMap(Self.squareTile)
                    if let key { artworkTile = (key, image) }
                    update.artwork = .some(image)
                }
            }
            // The tile is what shows; the encoded image (often hundreds of kilobytes) need not stay.
            if let encoded, let tile = artworkTile, tile.key == "\(encoded.count):\(encoded.prefix(64)):\(encoded.suffix(64))" {
                state["artworkData"] = ArtworkKey(key: tile.key)
            }
            latest = update
        }
        guard let latest else { return }
        DispatchQueue.main.async { [weak self] in
            guard let self, self.generation == generation else { return }
            self.onUpdate?(latest)
        }
    }

    /// Stands in `state` for encoded artwork that has been decoded.
    private struct ArtworkKey { let key: String }

    /// Fills a 128-point square tile from the image's centre, as Windows fills its artwork tile, so a
    /// 16:9 video thumbnail is cropped rather than squashed. Drawn once at 2x, so the full-size
    /// decoded original is not kept.
    private static func squareTile(_ image: NSImage) -> NSImage? {
        let size = image.size
        guard size.width > 0, size.height > 0 else { return nil }
        let side = min(size.width, size.height)
        let source = NSRect(x: (size.width - side) / 2, y: (size.height - side) / 2, width: side, height: side)
        let pixels = 256
        guard let space = CGColorSpace(name: CGColorSpace.sRGB),
              let context = CGContext(data: nil, width: pixels, height: pixels, bitsPerComponent: 8, bytesPerRow: 0, space: space,
                                      bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
        context.interpolationQuality = .high
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(cgContext: context, flipped: false)
        image.draw(in: NSRect(x: 0, y: 0, width: pixels, height: pixels), from: source, operation: .copy, fraction: 1)
        NSGraphicsContext.restoreGraphicsState()
        return context.makeImage().map { NSImage(cgImage: $0, size: NSSize(width: 128, height: 128)) }
    }

    // MARK: Commands

    /// A short `perl` run (send, seek or test) off the main thread; `done` gets the exit status.
    func run(_ command: [String], done: ((Int32) -> Void)? = nil) {
        let arguments = paths.arguments + command
        seekLock.lock(); seekBatch += 1; seekLock.unlock()
        commands.async {
            let status = Self.perl(arguments)
            if let done { DispatchQueue.main.async { done(status) } }
        }
    }

    /// Runs `perl` with the arguments and waits; on the commands queue only.
    @discardableResult private static func perl(_ arguments: [String]) -> Int32 {
        let task = Process()
        task.executableURL = Paths.perl
        task.arguments = arguments
        task.standardInput = FileHandle.nullDevice
        task.standardOutput = FileHandle.nullDevice
        task.standardError = FileHandle.nullDevice
        guard (try? task.run()) != nil else { return 1 }
        task.waitUntilExit()
        return task.terminationStatus
    }

    /// `force` skips the adapter's check against the app's command list, for an app that lists none.
    func send(_ command: MediaRemoteAdapter.Command, force: Bool = false, done: ((Int32) -> Void)? = nil) {
        run(["send"] + (force ? ["--force"] : []) + [String(command.rawValue)], done: done)
    }

    /// A drag reports every step; only the latest position waiting to be sent is sent.
    func seek(to seconds: Double) {
        seekLock.lock()
        let batch = seekBatch
        let scheduled = pendingSeeks[batch] != nil
        pendingSeeks[batch] = max(0, seconds)
        seekLock.unlock()
        guard !scheduled else { return }
        let arguments = paths.arguments
        commands.async { [weak self] in
            guard let self else { return }
            self.seekLock.lock()
            let target = self.pendingSeeks.removeValue(forKey: batch)
            self.seekLock.unlock()
            guard let target else { return }
            Self.perl(arguments + ["seek", String(Int64(target * 1_000_000))])
        }
    }
}
