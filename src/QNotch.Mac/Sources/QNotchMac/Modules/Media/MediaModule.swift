import AppKit
import QNotchMacCore

/// Now playing (spec/media.md). The adapter path follows the app macOS elects as now playing through
/// the bundled MediaRemote adapter (`MediaAdapterProcess`): one event-driven `stream` child, with
/// title, artwork, state, position and supported commands; controls go through the adapter too.
/// When the adapter cannot be used, the fallback path is the Music and Spotify one: their
/// distributed notifications (no permission) and Apple Events for controls, the position and
/// Music's artwork (macOS asks once per player, Privacy & Security, Automation; a player that is not
/// running is never launched). Progress is interpolated once a second only while it is on screen.
final class MediaModule: NotchModule {
    enum Path: Equatable { case adapter, fallback }

    private var context: ModuleContext!
    private(set) var path: Path = .adapter
    // Adapter path.
    private var adapter: MediaAdapterProcess?
    private(set) var adapterSession: NowPlaying?
    private var adapterArtwork: NSImage?
    private var retries = 0
    private var startedAt = Date.distantPast
    private var retry: DispatchWorkItem?
    /// Why the adapter is not used: missing files and a failed `test` hold for the whole run; a
    /// stream that ended may be tried again after waking.
    private var permanentFallback = false
    private var diagnosed = false
    private var diagnosis: DispatchWorkItem?
    // Fallback path.
    private(set) var sessions: [NowPlaying.Source: NowPlaying] = [:]
    private(set) var artwork: [NowPlaying.Source: NSImage] = [:]
    private(set) var selected: NowPlaying.Source?
    private(set) var message = ""
    private var visible = false
    private var queried = false
    private var tick: Timer?
    private var observers: [(NotificationCenter, NSObjectProtocol)] = []
    private let events = DispatchQueue(label: "qnotch.media.events", qos: .userInitiated)
    private let views = NSHashTable<AnyObject>.weakObjects()
    private let pills = NSHashTable<MediaPillView>.weakObjects()

    var current: NowPlaying? {
        if path == .adapter { return adapterSession }
        if let selected, let session = sessions[selected] { return session }
        return sessions.values.first { $0.playing } ?? sessions.values.first
    }

    func artwork(for session: NowPlaying) -> NSImage? {
        guard let source = session.source else { return adapterArtwork }
        return artwork[source]
    }

    var covers: PictureCovers { context.registries.covers }

    /// The Music/Spotify chips: fallback path only, when both have a track.
    var choices: [NowPlaying.Source] {
        path == .fallback && sessions.count > 1 ? NowPlaying.Source.allCases.filter { sessions[$0] != nil } : []
    }

    /// What a picture theme's line can show (spec/picture-themes.md, States), and the song it last showed.
    private let playingState = PillState("playing", symbol: "music.note"), pausedState = PillState("paused", symbol: "pause.fill")
    private var lastTrack: String?

    func initialize(_ context: ModuleContext) {
        self.context = context
        playingState.playback = { [weak self] in
            guard let self, let session = self.current else { return nil }
            let fraction = session.duration.flatMap { duration in
                duration > 0 ? session.position(at: Date()).map { $0 / duration } : nil
            }
            let seconds = session.rate > 0 ? session.duration.map { $0 / session.rate } : nil
            return PillPlayback(artwork: self.artwork(for: session), playing: session.playing, fraction: fraction, seconds: seconds)
        }
        context.registries.states.register(playingState)
        context.registries.states.register(pausedState)
        context.registries.cards.register(ViewContribution(id: "media", title: L.t("media.now-playing"), order: 20, symbol: "music.note", span: 2) { [unowned self] in
            self.track(MediaView(module: self, large: false))
        })
        context.registries.tabs.register(ViewContribution(id: "media", title: L.t("media.name"), order: 10, symbol: "music.note") { [unowned self] in
            self.track(MediaView(module: self, large: true))
        })
        context.registries.segments.register(SegmentContribution(id: "media.pill", order: 5, slot: .leading, destination: .tab("media"), destinationLabel: L.t("media.open-media")) { [weak self] in
            let view = MediaPillView()
            self?.pills.add(view)
            view.update(self?.current, artwork: self?.current.flatMap { self?.artwork(for: $0) })
            return view
        })
        // Snapshot, smoke and measure runs never start the adapter or touch real media.
        if Runtime.diagnostics { seedDemo(); changed(); return }
        let distributed = DistributedNotificationCenter.default()
        for source in NowPlaying.Source.allCases {
            observers.append((distributed, distributed.addObserver(forName: Notification.Name(source.notification), object: nil, queue: .main) { [weak self] note in
                self?.received(note.userInfo ?? [:], from: source)
            }))
        }
        let workspace = NSWorkspace.shared.notificationCenter
        observers.append((workspace, workspace.addObserver(forName: NSWorkspace.didTerminateApplicationNotification, object: nil, queue: .main) { [weak self] note in
            let id = (note.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication)?.bundleIdentifier
            if let source = NowPlaying.Source.allCases.first(where: { $0.rawValue == id }) { self?.sessions[source] = nil; self?.artwork[source] = nil; self?.changed() }
        }))
        startAdapter()
    }

    private func track<V: NSView & MediaDisplay>(_ view: V) -> NSView {
        views.add(view)
        view.reload()
        return view
    }

    func setVisibility(panel: Bool, activeTab: String) {
        visible = panel && (activeTab == "home" || activeTab == "media")
        // The first look asks running players what they play (the notifications only come on a change).
        if visible, path == .fallback, !queried, !Runtime.diagnostics { queried = true; NowPlaying.Source.allCases.forEach(query) }
        if visible, path == .fallback, let source = current?.source, current?.playing == true { syncPosition(source) }
        scheduleTick()
    }

    /// Waking tries an adapter whose stream ended once more (spec/media.md, Falling back).
    func systemDidWake() {
        guard !Runtime.diagnostics, path == .fallback, !permanentFallback, adapter != nil else { return }
        retries = 0
        startAdapter()
    }

    func stop() {
        observers.forEach { $0.0.removeObserver($0.1) }
        observers.removeAll()
        tick?.invalidate(); tick = nil
        retry?.cancel(); retry = nil
        diagnosis?.cancel(); diagnosis = nil
        adapter?.stop()
        adapter?.onUpdate = nil
        adapter?.onExit = nil
    }

    // MARK: Adapter path

    private func startAdapter() {
        if adapter == nil {
            guard let paths = MediaAdapterProcess.Paths.bundled() else { permanentFallback = true; return useFallback() }
            let process = MediaAdapterProcess(paths: paths)
            process.appName = Self.appName
            process.onUpdate = { [weak self] update in self?.adapterUpdated(update) }
            process.onExit = { [weak self] status, signaled in self?.adapterExited(status: status, signaled: signaled) }
            adapter = process
        }
        path = .adapter
        message = ""
        startedAt = Date()
        adapter?.start()
        changed()
    }

    /// The artwork comes only when it changes, so songs of one album keep the cover they share.
    func adapterUpdated(_ update: MediaAdapterProcess.Update) {
        guard path == .adapter else { return }
        adapterSession = update.session
        if let image = update.artwork { adapterArtwork = image }
        if update.session != nil { diagnosis?.cancel(); diagnosis = nil }
        changed()
    }

    private func adapterExited(status: Int32, signaled: Bool) {
        // A stream that ran for a minute worked; one that keeps crashing at once falls back after two retries.
        if Date().timeIntervalSince(startedAt) > 60 { retries = 0 }
        // Nothing reports the state while it waits.
        adapterSession = nil
        adapterArtwork = nil
        changed()
        switch MediaRemoteAdapter.exit(status: status, signaled: signaled, requested: false, retries: retries) {
        case .stopped: return
        case .fatal:
            // The adapter's own error stays for the run; crashes past their retries get another try on wake.
            if !signaled, status != 0 { permanentFallback = true }
            useFallback()
        case .retry(let delay):
            retries += 1
            let work = DispatchWorkItem { [weak self] in
                guard let self, self.path == .adapter else { return }
                self.retry = nil
                self.startedAt = Date()
                self.adapter?.start()
            }
            retry = work
            DispatchQueue.main.asyncAfter(deadline: .now() + delay, execute: work)
        }
    }

    /// Switches to Music and Spotify for this run (or until a wake retries the adapter).
    private func useFallback() {
        adapter?.stop()
        retry?.cancel(); retry = nil
        diagnosis?.cancel(); diagnosis = nil
        path = .fallback
        adapterSession = nil
        adapterArtwork = nil
        queried = false
        if visible { queried = true; NowPlaying.Source.allCases.forEach(query) }
        for source in sessions.keys where artwork[source] == nil { loadArtwork(source) }
        changed()
    }

    /// Music or Spotify says it plays while the stream has shown nothing: after 3 seconds, run the
    /// adapter's `test` once per launch. Something plays, so its fake item does not show.
    private func suspectAdapter() {
        guard path == .adapter, !diagnosed, adapterSession == nil, diagnosis == nil else { return }
        let work = DispatchWorkItem { [weak self] in
            guard let self else { return }
            self.diagnosis = nil
            guard self.path == .adapter, !self.diagnosed, self.adapterSession == nil, self.adapter?.canTest == true else { return }
            self.diagnosed = true
            self.adapter?.run(["test"]) { [weak self] status in
                guard let self, status != 0, self.path == .adapter else { return }
                self.permanentFallback = true
                self.useFallback()
            }
        }
        diagnosis = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 3, execute: work)
    }

    private static let names = NSCache<NSString, NSString>()
    private static func appName(_ bundleID: String) -> String {
        if let name = names.object(forKey: bundleID as NSString) { return name as String }
        let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: bundleID)
        let name = url.map { url -> String in
            let shown = FileManager.default.displayName(atPath: url.path) as NSString
            return shown.pathExtension == "app" ? shown.deletingPathExtension : shown as String
        } ?? bundleID
        names.setObject(name as NSString, forKey: bundleID as NSString)
        return name
    }

    // MARK: Events

    private func received(_ info: [AnyHashable: Any], from source: NowPlaying.Source) {
        if path == .adapter {
            // Shown only after a fall back, which then starts from the players' current tracks; no
            // Apple Events meanwhile. Also the hint for the adapter's diagnosis.
            let session = NowPlaying.from(notification: info, source: source)
            if session?.trackID != sessions[source]?.trackID { artwork[source] = nil }
            sessions[source] = session
            if session?.playing == true { selected = source; suspectAdapter() }
            return
        }
        guard var session = NowPlaying.from(notification: info, source: source) else {
            sessions[source] = nil
            artwork[source] = nil
            return changed()
        }
        let previous = sessions[source]
        if session.position == nil, let previous, previous.trackID == session.trackID { session.position = previous.position(at: Date()) }
        sessions[source] = session
        if session.playing { selected = source }
        if previous?.trackID != session.trackID { artwork[source] = nil; loadArtwork(source) }
        if visible, session.position == nil || source == .music { syncPosition(source) }
        changed()
    }

    private func changed() {
        if let selected, sessions[selected] == nil { self.selected = nil }
        for case let view as MediaDisplay in views.allObjects { view.reload() }
        let shown = current
        pills.allObjects.forEach { $0.update(shown, artwork: shown.flatMap { artwork(for: $0) }) }
        playingState.detailChanged?()
        playingState.set(shown?.playing == true, shown?.title ?? "")
        pausedState.set(shown.map { !$0.playing } ?? false, shown?.title ?? "")
        if let shown, shown.trackID != lastTrack {
            if lastTrack != nil, shown.playing { playingState.renew() }
            lastTrack = shown.trackID
        }
        context.shell?.segmentsChanged()
        scheduleTick()
    }

    /// Once a second, only while the card or tab is visible and something with a length plays.
    private func scheduleTick() {
        let needed = visible && (current.map { $0.playing && $0.duration != nil } ?? false)
        if needed, tick == nil {
            let timer = Timer(timeInterval: 1, repeats: true) { [weak self] _ in
                self?.playingState.detailChanged?()
                for case let view as MediaDisplay in self?.views.allObjects ?? [] { view.tick() }
            }
            timer.tolerance = 0.1
            RunLoop.main.add(timer, forMode: .common)
            tick = timer
        } else if !needed { tick?.invalidate(); tick = nil }
    }

    func select(_ source: NowPlaying.Source) { Analytics.record("media", "select_session");
        selected = source
        changed()
    }

    // MARK: Apple Events (fallback path)

    private static func running(_ source: NowPlaying.Source) -> Bool {
        !NSRunningApplication.runningApplications(withBundleIdentifier: source.rawValue).isEmpty
    }

    /// Runs on one serial queue; never targets a player that is not running (that would launch it).
    private func run(_ source: NowPlaying.Source, _ body: String, done: ((NSAppleEventDescriptor?) -> Void)? = nil) {
        guard Self.running(source), !Runtime.diagnostics else { done?(nil); return }
        let script = "tell application id \"\(source.rawValue)\"\n\(body)\nend tell"
        events.async { [weak self] in
            var error: NSDictionary?
            let result = NSAppleScript(source: script)?.executeAndReturnError(&error)
            DispatchQueue.main.async {
                if let code = error?[NSAppleScript.errorNumber] as? Int, code == -1743 {
                    self?.message = L.t("media.qnotch-may-not-control", source.name)
                    self?.changed()
                } else if error == nil, self?.message.isEmpty == false {
                    self?.message = ""
                    self?.changed()
                }
                done?(error == nil ? result : nil)
            }
        }
    }
    /// Asks a running player for its current track (one Automation prompt the first time).
    private func query(_ source: NowPlaying.Source) {
        let body = source == .music
            ? "if player state is stopped then return {}\nreturn {name of current track, artist of current track, album of current track, (duration of current track) * 1000, player position, player state as string, (persistent ID of current track) as string}"
            : "if player state is stopped then return {}\nreturn {name of current track, artist of current track, album of current track, duration of current track, player position, player state as string, id of current track}"
        run(source, body) { [weak self] result in
            guard let self, let result, result.numberOfItems >= 7 else { return }
            func item(_ index: Int) -> NSAppleEventDescriptor? { result.atIndex(index) }
            let state = item(6)?.stringValue ?? ""
            let info: [String: Any] = ["Name": item(1)?.stringValue ?? "", "Artist": item(2)?.stringValue ?? "", "Album": item(3)?.stringValue ?? "",
                                       source == .music ? "Total Time" : "Duration": item(4)?.doubleValue ?? 0,
                                       "Playback Position": item(5)?.doubleValue ?? 0,
                                       "Player State": state.lowercased().contains("play") ? "Playing" : state.lowercased().contains("pause") ? "Paused" : "Stopped",
                                       "Track ID": item(7)?.stringValue ?? ""]
            self.received(info, from: source)
        }
    }

    private func syncPosition(_ source: NowPlaying.Source) {
        run(source, "return player position") { [weak self] result in
            guard let self, let position = result?.doubleValue, var session = self.sessions[source] else { return }
            session.position = position
            session.positionAt = Date()
            self.sessions[source] = session
            self.playingState.detailChanged?()
            for case let view as MediaDisplay in self.views.allObjects { view.tick() }
        }
    }

    /// Music hands over the artwork itself; Spotify only offers a web address, which QNotch does not fetch.
    private func loadArtwork(_ source: NowPlaying.Source) {
        guard source == .music else { return }
        let track = sessions[source]?.trackID
        run(source, "return raw data of artwork 1 of current track") { [weak self] result in
            guard let self, self.sessions[source]?.trackID == track, let data = result?.data, let image = NSImage(data: data) else { return }
            image.size = NSSize(width: 128, height: 128)
            self.artwork[source] = image
            self.changed()
        }
    }

    func playPause() { Analytics.record("media", "play_pause");
        guard let session = current, session.controls.contains(.playPause) else { return }
        let now = Date()
        var updated = session
        updated.position = session.position(at: now)
        updated.positionAt = now
        updated.playing.toggle() // corrected by the next event
        guard let source = session.source else {
            adapterSession = updated
            changed()
            // The command the app accepts (MediaRemoteAdapter.controls enabled the button for one of them).
            let toggle = session.commands.contains(MediaRemoteAdapter.Command.togglePlayPause.rawValue) || session.commands.isEmpty
            adapter?.send(toggle ? .togglePlayPause : session.playing ? .pause : .play, force: session.commands.isEmpty) { [weak self] status in
                // Refused: the stream reports no change, so put back what it last said.
                guard let self, status != 0, self.adapterSession?.trackID == session.trackID, self.adapterSession?.playing == updated.playing else { return }
                self.adapterSession = session
                self.changed()
            }
            return
        }
        sessions[source] = updated
        changed()
        run(source, "playpause")
    }

    func next() { Analytics.record("media", "next")
        guard let session = current, session.controls.contains(.next) else { return }
        if let source = session.source { run(source, "next track") } else { adapter?.send(.nextTrack, force: session.commands.isEmpty) }
    }

    func previous() { Analytics.record("media", "previous")
        guard let session = current, session.controls.contains(.previous) else { return }
        if let source = session.source { run(source, "previous track") } else { adapter?.send(.previousTrack, force: session.commands.isEmpty) }
    }

    func seek(to seconds: Double) { Analytics.recordGesture("media", "seek") // the seek bar reports every drag step
        guard var session = current, session.controls.contains(.seek) else { return }
        defer { playingState.detailChanged?() }
        session.position = seconds
        session.positionAt = Date()
        guard let source = session.source else { adapterSession = session; adapter?.seek(to: seconds); return }
        sessions[source] = session
        run(source, "set player position to \(seconds)")
    }

    /// Smoke snapshots only: back to "Nothing playing".
    func clearForSmoke() {
        sessions = [:]
        selected = nil
        adapterSession = nil
        adapterArtwork = nil
        changed()
    }

    /// The adapter path's demo: what the adapter reports for Music.
    private func seedDemo() {
        var demo = NowPlaying(source: nil, title: "Teardrop", artist: "Massive Attack", album: "Mezzanine", playing: true,
                              duration: 330, position: 84, positionAt: Date(), trackID: "demo")
        demo.app = NowPlaying.Source.music.rawValue
        demo.appName = NowPlaying.Source.music.name
        adapterSession = demo
        visible = false
    }
}

// MARK: - Views

protocol MediaDisplay: AnyObject {
    func reload()
    func tick()
}

/// The playing app's icon, shown when it hands over no artwork.
private func appIcon(_ session: NowPlaying) -> NSImage {
    NSWorkspace.shared.urlForApplication(withBundleIdentifier: session.app).map { NSWorkspace.shared.icon(forFile: $0.path) }
        ?? NSImage(systemSymbolName: "music.note", accessibilityDescription: nil)!
}

/// A small artwork tile and the title, left of the notch, only while something plays.
final class MediaPillView: NSStackView {
    private let art = NSImageView()
    private let title = line("", size: 12, weight: .semibold, color: Palette.textPrimary)
    init() {
        super.init(frame: .zero)
        orientation = .horizontal
        spacing = 5
        size(art, width: 16, height: 16)
        art.wantsLayer = true
        art.layer?.cornerRadius = 3
        art.layer?.masksToBounds = true
        title.widthAnchor.constraint(lessThanOrEqualToConstant: 96).isActive = true
        [art, title].forEach(addArrangedSubview)
        identifier = NSUserInterfaceItemIdentifier("media-segment")
        setAccessibilityElement(true)
        setAccessibilityRole(.staticText)
        isHidden = true
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
    func update(_ session: NowPlaying?, artwork: NSImage?) {
        isHidden = !(session?.playing ?? false)
        // A hidden pill shows nothing: its image (an app icon is a LaunchServices lookup) and title
        // are set when it shows.
        guard let session, session.playing else { return }
        art.image = artwork ?? appIcon(session)
        title.stringValue = session.title
        setAccessibilityLabel(L.t("media.now-playing-title", session.title, session.subtitle))
    }
}

final class MediaView: NSView, MediaDisplay, HomeCardSizing {
    private weak var module: MediaModule?
    private let large: Bool
    private var compact = false
    private var infoMinimum: NSLayoutConstraint!
    private let art = PictureCoverView()
    private let title: NSTextField
    private let artist: NSTextField
    private let album = line("", size: 12, color: Palette.textTertiary)
    private let elapsed = line("", size: 10, color: Palette.textTertiary)
    private let total = line("", size: 10, color: Palette.textTertiary)
    private let seek = LevelSlider(label: L.t("media.position"))
    private let chips = NSStackView()
    private let play: HoverButton
    private let previousButton: HoverButton
    private let nextButton: HoverButton
    private let content: NSView
    /// Nothing playing (Windows MediaViews.Nothing): a glyph, a title and a hint, centered.
    private let empty: NSStackView
    private let emptyDetail: NSTextField

    init(module: MediaModule, large: Bool) {
        self.module = module
        self.large = large
        title = line("", size: large ? 22 : 15, weight: .semibold, color: Palette.textPrimary)
        artist = line("", size: large ? 14 : 12, color: Palette.textSecondary)
        play = HoverButton(symbol: "play.fill", style: large ? .accentCircle : .icon, symbolSize: large ? 17 : 15, label: L.t("media.play")) { [weak module] in module?.playPause() }
        emptyDetail = label(Self.emptyHint(large: large, adapter: module.path == .adapter), size: 12, color: Palette.textTertiary)
        emptyDetail.alignment = .center
        emptyDetail.preferredMaxLayoutWidth = 300
        let glyph = symbol("music.note", size: large ? 26 : 22, weight: .light, color: Palette.textTertiary)
        empty = column([glyph, line(L.t("media.nothing-playing"), size: large ? 15 : 14, weight: .semibold, color: Palette.textPrimary), emptyDetail],
                       spacing: 4, alignment: .centerX)
        empty.setCustomSpacing(8, after: glyph)
        previousButton = HoverButton(symbol: "backward.fill", style: .icon, symbolSize: 13, label: L.t("media.previous.tip")) { [weak module] in module?.previous() }
        nextButton = HoverButton(symbol: "forward.fill", style: .icon, symbolSize: 13, label: L.t("media.next.tip")) { [weak module] in module?.next() }
        let previous = previousButton, next = nextButton
        let side: CGFloat = large ? 200 : 74
        size(art, width: side, height: side)
        art.imageScaling = .scaleProportionallyUpOrDown
        art.wantsLayer = true
        art.ordinaryRadius = large ? 14 : 9
        art.layer?.masksToBounds = true
        chips.orientation = .horizontal
        chips.spacing = 4
        seek.step = 5
        elapsed.font = .monospacedDigitSystemFont(ofSize: 10, weight: .regular)
        total.font = .monospacedDigitSystemFont(ofSize: 10, weight: .regular)
        let times = large ? row([elapsed, spacer(), total], spacing: 4) : row([elapsed, seek, total], spacing: 6)
        let controls = row([previous, play, next], spacing: 10)
        let info = column(large ? [chips, title, artist, album, seek, times, controls] : [title, artist, times, row([chips, spacer(), previous, play, next], spacing: 2)], spacing: large ? 6 : 2)
        if large { info.setCustomSpacing(16, after: album); seek.widthAnchor.constraint(equalTo: info.widthAnchor).isActive = true }
        else { info.setCustomSpacing(6, after: artist) }
        times.widthAnchor.constraint(equalTo: info.widthAnchor).isActive = true
        if let last = info.arrangedSubviews.last, !large { last.widthAnchor.constraint(equalTo: info.widthAnchor).isActive = true }
        content = row([art, info], spacing: large ? 24 : 14)
        (content as? NSStackView)?.alignment = .centerY
        super.init(frame: .zero)
        // spec/media.md, Diagnostics: the controls checks and the debug channel press.
        for (control, id) in [(previousButton, "media-previous"), (play, "media-play"), (nextButton, "media-next")] as [(NSView, String)] {
            control.identifier = NSUserInterfaceItemIdentifier(id)
        }
        seek.identifier = NSUserInterfaceItemIdentifier("media-seek")
        seek.changed = { [weak module] value in module?.seek(to: value) }
        embed(content, in: self, inset: large ? NSEdgeInsets(top: 20, left: 20, bottom: 20, right: 20) : NSEdgeInsetsZero, fill: !large)
        infoMinimum = info.widthAnchor.constraint(greaterThanOrEqualToConstant: large ? 360 : 250)
        infoMinimum.isActive = true
        if !large {
            for field in [title, artist] {
                field.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
                field.widthAnchor.constraint(lessThanOrEqualTo: info.widthAnchor).isActive = true
            }
        }
        empty.translatesAutoresizingMaskIntoConstraints = false
        addSubview(empty)
        NSLayoutConstraint.activate([empty.centerXAnchor.constraint(equalTo: centerXAnchor), empty.centerYAnchor.constraint(equalTo: centerYAnchor),
                                     empty.widthAnchor.constraint(lessThanOrEqualTo: widthAnchor)])
    }

    func setHomeCardSize(_ size: HomeCardSize) {
        guard !large else { return }
        compact = size == .small
        art.isHidden = compact
        chips.isHidden = compact
        infoMinimum.constant = compact ? 0 : 250
        emptyDetail.preferredMaxLayoutWidth = compact ? 180 : 300
        tick()
    }

    /// spec/media.md, Wording: any app on the adapter path, Music or Spotify on the fallback path.
    private static func emptyHint(large: Bool, adapter: Bool) -> String {
        if adapter { return large ? L.t("media.start-music-or-a-video-in") : L.t("media.play-something-and-it-shows-up") }
        return large ? L.t("media.play-something-in-music-or-spotify-and") : L.t("media.play-something-in-music-or-spotify")
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    func reload() {
        guard let module else { return }
        let session = module.current
        content.isHidden = session == nil
        empty.isHidden = session != nil
        emptyDetail.stringValue = module.message.isEmpty ? Self.emptyHint(large: large, adapter: module.path == .adapter) : module.message
        guard let session else { return }
        art.ordinary = module.artwork(for: session) ?? appIcon(session)
        if Palette.pictures?.parts.contains(where: { $0.media != nil }) == true { module.covers.attach(art) }
        else { art.show(nil) }
        title.stringValue = session.title
        artist.stringValue = session.subtitle
        album.stringValue = session.playing ? session.album : [session.album, L.t("media.paused")].filter { !$0.isEmpty }.joined(separator: " · ")
        play.setSymbol(session.playing ? "pause.fill" : "play.fill", size: large ? 17 : 14, label: session.playing ? L.t("media.pause") : L.t("media.play"))
        chips.arrangedSubviews.forEach { $0.removeFromSuperview() }
        for source in module.choices {
            let chip = HoverButton(source.name, style: .chip) { [weak module] in module?.select(source) }
            chip.isSelectedLook = source == session.source
            chips.addArrangedSubview(chip)
        }
        for (button, control) in [(previousButton, NowPlaying.Controls.previous), (play, .playPause), (nextButton, .next)] {
            button.isEnabled = session.controls.contains(control)
            button.alphaValue = button.isEnabled ? 1 : 0.35
        }
        seek.isEnabled = session.controls.contains(.seek)
        if !module.message.isEmpty { album.stringValue = module.message }
        tick()
    }

    func tick() {
        guard let session = module?.current else { return }
        let hasTimeline = session.duration != nil
        seek.isHidden = !hasTimeline
        elapsed.isHidden = !hasTimeline
        total.isHidden = !hasTimeline || compact
        guard let duration = session.duration else { return }
        // While a drag holds the knob, the stream's older positions must not pull it back.
        let position = seek.tracking ? seek.value : session.position(at: Date()) ?? 0
        seek.maxValue = duration
        seek.value = position
        elapsed.stringValue = NowPlaying.time(position)
        total.stringValue = NowPlaying.time(duration)
    }
}
