import AppKit
import QNotchMacCore

private protocol TimerDisplay: AnyObject {
    func update(countdown: Countdown, now: Date, animated: Bool)
}

final class TimerModule: NotchModule {
    static let presets = [5, 15, 25, 50]
    private var context: ModuleContext!
    private var preferences = TimerSettings()
    private(set) var countdown = Countdown(duration: 25 * 60)
    private var wake: Timer?
    private var visible = false
    /// Completion stays in the notch until the panel has been seen.
    private var completionUnseen = false
    private let displays = NSHashTable<AnyObject>.weakObjects()
    private let rings = NSHashTable<ProgressRing>.weakObjects()
    private let texts = NSHashTable<NSTextField>.weakObjects()
    private var segmentState = ""
    private(set) var wakeCount = 0
    var hasScheduledWake: Bool { wake?.isValid == true }

    /// What a picture theme's line can show (spec/picture-themes.md, States).
    private let endedState = PillState("timer-ended", symbol: "timer"), runningState = PillState("timer", symbol: "timer")

    func initialize(_ context: ModuleContext) {
        self.context = context
        preferences = context.settings.load("timer", default: TimerSettings())
        preferences.minutes = min(180, max(1, preferences.minutes))
        countdown = Countdown(duration: TimeInterval(preferences.minutes * 60))
        context.sounds.add("timer.done", title: L.t("timer.timer-is-up"), hint: L.t("timer.a-countdown-reached-zero"), defaultName: "Glass", order: 30)
        let registry = context.registries
        registry.states.register(endedState)
        registry.states.register(runningState)
        registry.cards.register(ViewContribution(id: "timer", title: L.t("timer.name"), order: 26, symbol: "timer") { [unowned self] in
            self.track(TimerCardView(module: self))
        })
        registry.tabs.register(ViewContribution(id: "timer", title: L.t("timer.name"), order: 10, symbol: "timer") { [unowned self] in
            self.track(TimerTabView(module: self))
        })
        registry.segments.register(SegmentContribution(id: "timer.ring", order: 7, slot: .leading, destination: .tab("timer"), destinationLabel: L.t("timer.open-timer")) { [weak self] in
            let ring = ProgressRing(lineWidth: 2.5)
            size(ring, width: 15, height: 15)
            ring.setAccessibilityElement(false)
            self?.rings.add(ring)
            self?.refreshSegments(notify: false)
            return ring
        })
        registry.segments.register(SegmentContribution(id: "timer.pill", order: 7, slot: .trailing, destination: .tab("timer"), destinationLabel: L.t("timer.open-timer")) { [weak self] in
            let text = line("", size: 13, weight: .semibold, color: Palette.textPrimary)
            text.font = .rounded(13, weight: .semibold, monospacedDigits: true)
            text.setContentCompressionResistancePriority(.required, for: .horizontal)
            text.setAccessibilityIdentifier("timer-segment")
            self?.texts.add(text)
            self?.refreshSegments(notify: false)
            return text
        })
        registry.searchSources.register(SearchSource(id: "timer", order: 10) { [weak self] query in
            guard let self, "timer countdown focus pomodoro".localizedCaseInsensitiveContains(query) else { return [] }
            return [SearchHit(title: L.t("timer.name"), detail: self.countdown.isRunning ? L.t("timer.running-open-the-timer") : L.t("timer.start-a-focus-countdown"), symbol: "timer") { [weak self] in
                self?.context.shell?.selectTab("timer")
            }]
        })
        registry.settingsSections.register(ViewContribution(id: "timer", title: L.t("timer.countdown"), order: 30, symbol: "timer", tint: .systemOrange) { [weak self] in
            self?.makeSettings() ?? NSView()
        })
    }

    private func track(_ view: NSView & TimerDisplay) -> NSView {
        displays.add(view)
        view.update(countdown: countdown, now: Date(), animated: false)
        return view
    }

    func setVisibility(panel: Bool, activeTab: String) {
        let next = panel && (activeTab == "home" || activeTab == "timer")
        if panel, completionUnseen { completionUnseen = false }
        guard next != visible else { refreshSegments(); return }
        visible = next
        refresh()
    }

    func systemDidWake() { refresh() }
    func stop() { wake?.invalidate(); wake = nil; visible = false }
    deinit { wake?.invalidate() }

    func toggle() { Analytics.record("pomodoro", countdown.isRunning ? "pause" : "start"); completionUnseen = false; countdown.toggle(at: Date()); refresh(animated: true) }
    func reset() { Analytics.record("pomodoro", "reset"); completionUnseen = false; countdown.reset(); refresh(animated: true) }
    func choose(minutes: Int) { Analytics.recordGesture("pomodoro", "set_duration") // a wheel spin is one choice
        preferences.minutes = min(180, max(1, minutes))
        completionUnseen = false
        countdown.reset(duration: TimeInterval(preferences.minutes * 60))
        context.settings.save("timer", preferences)
        refresh(animated: true)
    }
    var isActive: Bool { countdown.isRunning || isPaused }
    var isPaused: Bool { !countdown.isRunning && !countdown.finished && countdown.remaining < countdown.duration }

    // Also used by the isolated native smoke test to exercise the actual scheduler.
    func startShortTimer(seconds: TimeInterval) {
        countdown.reset(duration: seconds)
        countdown.toggle(at: Date())
        refresh()
    }

    private func refresh(animated: Bool = false) {
        wake?.invalidate()
        wake = nil
        let now = Date()
        if countdown.refresh(at: now) {
            completionUnseen = !visible
            if preferences.playSound { context.sounds.play("timer.done") }
            let minutes = Int(countdown.duration / 60)
            if countdown.duration.truncatingRemainder(dividingBy: 60) == 0 {
                countdown.lineUp(duration: TimeInterval(Countdown.nextBlock(after: minutes) * 60))
            }
            if preferences.openWhenDone, !visible {
                // Opening makes the card visible, which refreshes the views and the wings.
                DispatchQueue.main.async { [weak self] in self?.context.shell?.tryOpenPanel(tab: "home", linger: 5) }
            }
        }
        if visible {
            for case let view as TimerDisplay in displays.allObjects { view.update(countdown: countdown, now: now, animated: animated || countdown.isRunning) }
        }
        refreshSegments()
        guard let delay = countdown.nextWake(at: now, visible: visible) else { return }
        let timer = Timer(timeInterval: delay, repeats: false) { [weak self] _ in
            guard let self else { return }
            self.wakeCount += 1
            self.refresh()
        }
        timer.tolerance = visible ? 0.05 : 0.2
        RunLoop.main.add(timer, forMode: .common)
        wake = timer
    }

    /// Collapsed status: ring on the left, time on the right. Hidden while idle.
    private func refreshSegments(notify: Bool = true) {
        let now = Date()
        let shown = countdown.isRunning || isPaused || completionUnseen
        let text = completionUnseen || countdown.finished ? L.t("timer.done") : countdown.isRunning ? countdown.shortText(at: now) : countdown.text(at: now)
        let color = completionUnseen ? Palette.accent : isPaused ? Palette.textSecondary : Palette.textPrimary
        for label in texts.allObjects {
            if label.stringValue != text { label.stringValue = text }
            label.textColor = color
            label.isHidden = !shown
            label.setAccessibilityLabel(shown ? L.t("timer.timer-value", text) : nil)
        }
        for ring in rings.allObjects {
            ring.color = isPaused ? Palette.textTertiary : Palette.accent
            ring.set(progress: completionUnseen ? 1 : countdown.progress(at: now), animated: notify)
            ring.isHidden = !shown
        }
        let ended = countdown.finished || completionUnseen
        endedState.set(ended, L.t("timer.time-is-up"))
        runningState.set(!ended && (countdown.isRunning || isPaused), text)
        let signature = shown ? text : ""
        guard signature != segmentState else { return }
        segmentState = signature
        if notify { context?.shell?.segmentsChanged() }
    }

    private func makeSettings() -> NSView {
        let width = SettingsController.contentWidth
        let sound = ActionSwitch(L.t("timer.settings.play-a-sound-when-time-is-up"), value: preferences.playSound) { [weak self] value in
            guard let self else { return }
            Analytics.setting("timer_sound", enabled: value); self.preferences.playSound = value
            self.context.settings.save("timer", self.preferences)
        }
        var titles = Self.presets.map { L.p("timer.minutes", $0) }
        var values = Self.presets
        if !values.contains(preferences.minutes) { titles.append(L.p("timer.minutes", preferences.minutes)); values.append(preferences.minutes) }
        let length = ActionPopUp(L.t("timer.settings.default-length"), items: titles, selected: values.firstIndex(of: preferences.minutes) ?? 0) { [weak self] index in
            self?.choose(minutes: values[index])
        }
        let open = ActionSwitch(L.t("timer.settings.open-the-panel-when-time-is-up"), value: preferences.openWhenDone) { [weak self] value in
            guard let self else { return }
            Analytics.setting("timer_open_when_done", enabled: value); self.preferences.openWhenDone = value
            self.context.settings.save("timer", self.preferences)
        }
        return settingsGroup([
            settingsRow(L.t("timer.settings.open-the-panel-when-time-is-up"), detail: L.t("timer.settings.open-the-panel-when-time-is-up.hint"), control: open, width: width),
            settingsRow(L.t("timer.settings.play-a-sound"), detail: L.t("timer.settings.play-a-sound.hint"), control: sound, width: width),
            settingsRow(L.t("timer.settings.length"), detail: L.t("timer.settings.length.hint"), control: length, width: width)
        ], footer: L.t("timer.settings.after-a-25-or-50-minute"), width: width)
    }

    func status(at now: Date) -> String {
        countdown.finished ? L.t("timer.time-is-up") : countdown.isRunning ? L.t("timer.focusing") : isPaused ? L.t("timer.paused") : L.t("timer.ready")
    }
}

// MARK: - Home card

private final class TimerCardView: NSView, TimerDisplay {
    private let time = line("25:00", size: 30, weight: .semibold, color: Palette.textPrimary)
    private let status = line(L.t("timer.ready"), size: 12, color: Palette.textTertiary)
    private let start: HoverButton
    private let resetButton: HoverButton
    private let progress = ProgressBar()
    private let presets: ChipPicker
    private weak var module: TimerModule?
    private var scrolled: CGFloat = 0

    init(module: TimerModule) {
        self.module = module
        start = HoverButton(symbol: "play.fill", style: .icon, symbolSize: 15, label: L.t("timer.start-countdown")) { [weak module] in module?.toggle() }
        resetButton = HoverButton(symbol: "arrow.counterclockwise", style: .icon, symbolSize: 14, label: L.t("timer.reset-countdown")) { [weak module] in module?.reset() }
        presets = ChipPicker(values: TimerModule.presets, format: { "\($0)" }, label: { L.p("timer.minutes-tip", $0) }) { [weak module] in module?.choose(minutes: $0) }
        super.init(frame: .zero)
        time.font = .rounded(24, weight: .semibold, monospacedDigits: true)
        time.setAccessibilityIdentifier("timer-remaining")
        start.setAccessibilityIdentifier("timer-toggle")
        start.tint = Palette.textPrimary
        time.setContentCompressionResistancePriority(.required, for: .horizontal)
        let readout = column([time, status], spacing: 0)
        let top = row([readout, spacer(), start, resetButton], spacing: 2)
        let stack = column([top, progress, presets], spacing: 8)
        stack.setCustomSpacing(10, after: progress)
        embed(stack, in: self, inset: 0)
        for view in [top, progress] { view.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true }
        toolTip = L.t("timer.scroll-to-change-the-length.tip")
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    func update(countdown: Countdown, now: Date, animated: Bool) {
        let text = countdown.text(at: now)
        if time.stringValue != text { time.stringValue = text }
        status.stringValue = module?.status(at: now) ?? ""
        status.textColor = countdown.finished ? Palette.accent : Palette.textTertiary
        let running = countdown.isRunning
        start.setSymbol(running ? "pause.fill" : "play.fill", size: 15, label: running ? L.t("timer.pause-countdown") : L.t("timer.start-countdown"))
        progress.set(progress: countdown.progress(at: now), animated: animated)
        presets.select(TimerModule.presets.contains(Int(countdown.duration / 60)) && countdown.duration.truncatingRemainder(dividingBy: 60) == 0 ? Int(countdown.duration / 60) : nil)
    }

    override func scrollWheel(with event: NSEvent) {
        guard let module, !module.isActive else { return super.scrollWheel(with: event) }
        scrolled += event.hasPreciseScrollingDeltas ? event.scrollingDeltaY / 12 : event.scrollingDeltaY
        let steps = Int(scrolled.rounded(.towardZero))
        guard steps != 0 else { return }
        scrolled -= CGFloat(steps)
        module.choose(minutes: Int(module.countdown.duration / 60) + steps)
    }
}

// MARK: - Timer tab

private final class TimerTabView: NSView, TimerDisplay {
    private let ring = ProgressRing(lineWidth: 6)
    private let time = line("25:00", size: 30, weight: .semibold, color: Palette.textPrimary)
    private let status = line(L.t("timer.ready"), size: 12, color: Palette.textSecondary)
    private let headline = line(L.t("timer.focus-timer"), size: 15, weight: .semibold, color: Palette.textPrimary)
    private let detail = line("", size: 12, color: Palette.textTertiary)
    private let start: HoverButton
    private let presets: ChipPicker
    private weak var module: TimerModule?

    init(module: TimerModule) {
        self.module = module
        start = HoverButton(symbol: "play.fill", style: .accentCircle, symbolSize: 17, label: L.t("timer.start-countdown")) { [weak module] in module?.toggle() }
        presets = ChipPicker(values: TimerModule.presets, format: { "\($0) min" }, label: { L.p("timer.minutes-tip", $0) }) { [weak module] in module?.choose(minutes: $0) }
        super.init(frame: .zero)
        time.font = .rounded(30, weight: .semibold, monospacedDigits: true)
        time.alignment = .center
        time.setAccessibilityIdentifier("timer-remaining")
        start.setAccessibilityIdentifier("timer-toggle")
        let reset = HoverButton(symbol: "arrow.counterclockwise", style: .plain, symbolSize: 14, label: L.t("timer.reset-countdown")) { [weak module] in module?.reset() }
        size(reset, width: 44, height: 44)
        reset.layer?.cornerRadius = 22
        reset.layer?.cornerCurve = .circular

        let dial = NSView()
        size(dial, width: 148, height: 148)
        let readout = column([time, status], spacing: 2, alignment: .centerX)
        for view in [ring, readout] as [NSView] {
            view.translatesAutoresizingMaskIntoConstraints = false
            dial.addSubview(view)
        }
        NSLayoutConstraint.activate([
            ring.leadingAnchor.constraint(equalTo: dial.leadingAnchor), ring.trailingAnchor.constraint(equalTo: dial.trailingAnchor),
            ring.topAnchor.constraint(equalTo: dial.topAnchor), ring.bottomAnchor.constraint(equalTo: dial.bottomAnchor),
            readout.centerXAnchor.constraint(equalTo: dial.centerXAnchor), readout.centerYAnchor.constraint(equalTo: dial.centerYAnchor)
        ])
        let side = column([column([headline, detail], spacing: 3), row([start, reset], spacing: 10), presets], spacing: 16)
        let layout = row([dial, side], spacing: 28)
        layout.translatesAutoresizingMaskIntoConstraints = false
        addSubview(layout)
        NSLayoutConstraint.activate([
            layout.centerYAnchor.constraint(equalTo: centerYAnchor),
            layout.leadingAnchor.constraint(equalTo: leadingAnchor, constant: 18),
            layout.trailingAnchor.constraint(lessThanOrEqualTo: trailingAnchor)
        ])
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    func update(countdown: Countdown, now: Date, animated: Bool) {
        let text = countdown.text(at: now)
        if time.stringValue != text { time.stringValue = text }
        let state = module?.status(at: now) ?? ""
        status.stringValue = state
        status.textColor = countdown.finished ? Palette.accent : Palette.textSecondary
        ring.color = module?.isPaused == true ? Palette.textTertiary : Palette.accent
        ring.set(progress: countdown.finished ? 0 : countdown.progress(at: now), animated: animated)
        let minutes = Int(countdown.duration / 60)
        detail.stringValue = countdown.isRunning ? L.t("timer.ends-at", Self.clock.string(from: now.addingTimeInterval(countdown.secondsLeft(at: now))))
            : countdown.finished ? L.t("timer.nice-work-pick-a-length-to") : L.p("timer.minute-session", minutes)
        let running = countdown.isRunning
        start.setSymbol(running ? "pause.fill" : "play.fill", size: 17, label: running ? L.t("timer.pause-countdown") : L.t("timer.start-countdown"))
        presets.select(TimerModule.presets.contains(minutes) && countdown.duration.truncatingRemainder(dividingBy: 60) == 0 ? minutes : nil)
    }

    private static let clock: DateFormatter = {
        let formatter = DateFormatter()
        formatter.timeStyle = .short
        return formatter
    }()
}
