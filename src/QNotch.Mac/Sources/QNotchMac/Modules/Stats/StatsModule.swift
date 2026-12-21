import AppKit
import QNotchMacCore

/// CPU, memory, GPU, network, battery and clock (Windows StatsModule): a System card on Home and
/// optional status in the wings. Samples once a second while the card is on screen, every five
/// seconds while collapsed only if a sampled stat is shown in the wings, and not at all otherwise.
/// Battery is pushed by IOKit, and plugging in, unplugging and a low battery peek
/// (spec/battery-peeks.md); the clock fires on minute boundaries.
final class StatsModule: NotchModule {
    enum Kind: String, CaseIterable { case cpu, memory, gpu, network, battery, clock }

    private var context: ModuleContext!
    private(set) var settings = StatsSettings()
    private let sampler = SystemSampler()
    private let queue = DispatchQueue(label: "qnotch.stats", qos: .utility)
    let battery = BatteryWatch()
    private var peeks = BatteryPeekTracker()
    private var powerObservers: [NSObjectProtocol] = []
    /// From going to sleep until `wakeSettle` seconds after the wake, every reading is a starting point.
    private var asleep = false
    private var wokeAt: TimeInterval?
    static let wakeSettle: TimeInterval = 10
    /// A deferred plug-in reads again after this long: when charging never starts (a charge limit,
    /// Optimized Battery Charging) no further notification may come for minutes.
    static let pendingFollowUp: TimeInterval = 1.5
    private var followUp: Timer?
    private(set) var sample: StatsSample?
    private var cardVisible = false
    private var wake: Timer?
    private var clock: Timer?
    private var sampling = false
    private var generation = 0
    private let cards = NSHashTable<StatsCardView>.weakObjects()
    private var segments: [Kind: NSHashTable<StatSegmentView>] = [:]
    private(set) var sampleCount = 0
    var hasScheduledWake: Bool { wake?.isValid == true }

    /// What a picture theme's line can show (spec/picture-themes.md, States), from the readings the wings take anyway.
    private let clockState = PillState("clock", symbol: "clock"), cpuHigh = PillState("cpu-high", symbol: "cpu"),
                batteryLow = PillState("battery-low", symbol: "battery.25")
    /// Readings of 85% or more in a row, and whether the processor counts as busy: from two of them until it is under 70%.
    private var highReadings = 0, cpuIsHigh = false

    func initialize(_ context: ModuleContext) {
        self.context = context
        settings = context.settings.load("stats", default: StatsSettings())
        batteryLow.level = { [weak self] in self?.pillLevel }
        for state in [clockState, cpuHigh, batteryLow] { context.registries.states.register(state) }
        context.registries.cards.register(ViewContribution(id: "system", title: L.t("stats.system"), order: 10, symbol: "cpu") { [unowned self] in
            let card = StatsCardView()
            self.cards.add(card)
            card.update(self.sample, gpuAvailable: self.sampler.gpuAvailable)
            return card
        })
        let slots: [(Kind, Int, SegmentSlot)] = [(.cpu, 10, .leading), (.memory, 11, .trailing), (.gpu, 12, .leading),
                                                 (.network, 13, .leading), (.battery, 15, .trailing), (.clock, 20, .trailing)]
        for (kind, order, slot) in slots {
            segments[kind] = .weakObjects()
            let hasDetails = [.cpu, .memory, .gpu, .network].contains(kind)
            let details: String?
            switch kind {
            case .cpu: details = L.t("stats.open-cpu-details")
            case .memory: details = L.t("stats.open-memory-details")
            case .gpu: details = L.t("stats.open-gpu-details")
            case .network: details = L.t("stats.open-network-details")
            case .battery, .clock: details = nil
            }
            context.registries.segments.register(SegmentContribution(id: "stats." + kind.rawValue, order: order, slot: slot,
                destination: hasDetails ? .card("system", emphasis: kind.rawValue, allowsHiddenDetail: true) : nil,
                destinationLabel: details) { [weak self] in
                let view = StatSegmentView(kind: kind)
                self?.segments[kind]?.add(view)
                self?.refreshSegments(notify: false)
                return view
            })
        }
        context.registries.settingsSections.register(ViewContribution(id: "stats", title: L.t("stats.system-stats"), order: 20, symbol: "cpu", tint: .systemTeal) { [weak self] in
            self?.makeSettings() ?? NSView()
        })
        battery.changed = { [weak self] in
            self?.refreshSegments()
            self?.batteryChanged()
        }
        // The OS can report a stale level or power source around a wake (spec/battery-peeks.md).
        let workspace = NSWorkspace.shared.notificationCenter
        powerObservers = [
            workspace.addObserver(forName: NSWorkspace.willSleepNotification, object: nil, queue: .main) { [weak self] _ in
                self?.asleep = true
                self?.peeks.reset()
                self?.cancelFollowUp()
            },
            workspace.addObserver(forName: NSWorkspace.didWakeNotification, object: nil, queue: .main) { [weak self] _ in
                guard let self else { return }
                self.asleep = false
                self.wokeAt = ProcessInfo.processInfo.systemUptime
                if self.settings.watchesPeeks { self.batteryBaseline() }
            }
        ]
        applySettings()
        if settings.watchesPeeks { batteryBaseline() }
    }

    func setVisibility(panel: Bool, activeTab: String) {
        let next = panel && activeTab == "home"
        guard next != cardVisible else { return }
        cardVisible = next
        schedule(immediately: next)
    }

    func systemDidWake() {
        schedule(immediately: true)
        scheduleClock()
    }

    func stop() {
        generation += 1
        wake?.invalidate(); wake = nil
        clock?.invalidate(); clock = nil
        battery.stop()
        cancelFollowUp()
        powerObservers.forEach(NSWorkspace.shared.notificationCenter.removeObserver)
        powerObservers = []
    }

    func set(_ change: (inout StatsSettings) -> Void) {
        let before = settings
        change(&settings)
        context.settings.save("stats", settings)
        // A switch turned on starts from the reading it finds, never from one taken before it was off.
        let switchedOn = settings.powerPeek && !before.powerPeek || settings.lowBattery && !before.lowBattery
        if switchedOn { peeks.reset() }
        applySettings()
        if switchedOn { batteryBaseline() }
    }

    private func applySettings() {
        if settings.watchesBattery { battery.start() } else { battery.stop() }
        scheduleClock()
        schedule(immediately: true)
        refreshSegments()
    }

    // MARK: Sampling

    private var interval: TimeInterval? { cardVisible ? 1 : settings.sampledWing ? 5 : nil }

    private func schedule(immediately: Bool) {
        wake?.invalidate()
        wake = nil
        guard let interval else { return }
        if immediately { takeSample() }
        let timer = Timer(timeInterval: interval, repeats: false) { [weak self] _ in
            self?.takeSample()
            self?.schedule(immediately: false)
        }
        timer.tolerance = interval * 0.1
        RunLoop.main.add(timer, forMode: .common)
        wake = timer
    }

    private func takeSample() {
        guard !sampling else { return }
        sampling = true
        let wantsGPU = cardVisible || settings.wingGPU
        let wantsNetwork = cardVisible || settings.wingNetwork
        let generation = generation
        queue.async { [sampler] in
            let reading = sampler.sample(gpu: wantsGPU, network: wantsNetwork)
            DispatchQueue.main.async { [weak self] in
                guard let self, self.generation == generation else { return }
                self.sampling = false
                self.sampleCount += 1
                self.show(reading)
            }
        }
    }

    /// A new reading: the card while it is on screen, and the wings.
    func show(_ reading: StatsSample) {
        guard reading != sample else { return }
        sample = reading
        if let cpu = reading.cpu {
            highReadings = cpu >= 85 ? highReadings + 1 : 0
            if cpu < 70 { cpuIsHigh = false } else if highReadings >= 2 { cpuIsHigh = true }
        }
        if cardVisible { cards.allObjects.forEach { $0.update(reading, gpuAvailable: sampler.gpuAvailable) } }
        refreshSegments()
    }

    /// Smoke snapshots only: one synchronous reading, so the rendered card shows real values.
    func sampleNow() {
        let reading = queue.sync { sampler.sample(gpu: true, network: true) }
        sample = reading
        sampleCount += 1
        cards.allObjects.forEach { $0.update(reading, gpuAvailable: sampler.gpuAvailable) }
        refreshSegments()
    }

    /// One-shot to the next minute boundary, only while the clock is shown.
    private func scheduleClock() {
        clock?.invalidate()
        clock = nil
        guard settings.wingClock else { return }
        let now = Date()
        let next = Calendar.current.nextDate(after: now, matching: DateComponents(second: 0), matchingPolicy: .nextTime) ?? now.addingTimeInterval(60)
        let timer = Timer(fireAt: next.addingTimeInterval(0.03), interval: 0, target: self, selector: #selector(clockTick), userInfo: nil, repeats: false)
        timer.tolerance = 0.2
        RunLoop.main.add(timer, forMode: .common)
        clock = timer
    }

    @objc private func clockTick() {
        refreshSegments()
        scheduleClock()
    }

    // MARK: Battery peeks

    /// The next reading sets the starting point; the current one is it.
    private func batteryBaseline(refresh: Bool = true) {
        cancelFollowUp()
        peeks.reset()
        if refresh { battery.refresh() }
        _ = peeks.observe(battery.state, power: settings.powerPeek, low: settings.lowBattery)
    }

    private func batteryChanged() {
        guard settings.watchesPeeks else { return }
        if asleep || wokeAt.map({ ProcessInfo.processInfo.systemUptime - $0 < Self.wakeSettle }) == true {
            return batteryBaseline(refresh: false)
        }
        observeBattery()
    }

    /// Feeds the current reading to the tracker and shows its peek; a deferred plug-in reads again soon.
    private func observeBattery() {
        cancelFollowUp()
        let peek = peeks.observe(battery.state, power: settings.powerPeek, low: settings.lowBattery)
        if peeks.pending {
            // One shot, gone once it fires or the tracker resets.
            let timer = Timer(timeInterval: Self.pendingFollowUp, repeats: false) { [weak self] _ in
                guard let self else { return }
                self.followUp = nil
                guard self.peeks.pending else { return }
                // A changed reading arrives through `changed`; an unchanged one is fed here.
                self.battery.refresh()
                if self.peeks.pending, self.settings.watchesPeeks, !self.asleep { self.observeBattery() }
            }
            timer.tolerance = 0.2
            RunLoop.main.add(timer, forMode: .common)
            followUp = timer
        }
        guard let peek else { return }
        let content = Self.peekContent(peek)
        context.shell?.peek(symbol: content.symbol, tint: content.tint, leading: content.leading, trailing: content.trailing, seconds: Self.peekSeconds)
    }

    private func cancelFollowUp() {
        followUp?.invalidate()
        followUp = nil
    }

    /// The shell's usual peek length (Windows Peek's default of 4 seconds).
    static let peekSeconds: TimeInterval = 4

    static func peekContent(_ peek: BatteryPeek) -> (symbol: String, tint: NSColor, leading: String, trailing: String) {
        switch peek {
        case .charging(let percent): return ("battery.100.bolt", .systemGreen, L.t("stats.charging"), "\(percent)%")
        case .pluggedIn(let percent): return ("battery.100.bolt", Palette.textPrimary, L.t("stats.plugged-in"), "\(percent)%")
        case .onBattery(let percent):
            return (SystemStats.batterySymbol(percent: percent, charging: false), Palette.textPrimary, L.t("stats.on-battery"), "\(percent)%")
        case .low(let percent, let threshold):
            return (SystemStats.batterySymbol(percent: percent, charging: false), threshold <= 10 ? .systemRed : .systemOrange, L.t("stats.battery-low"), "\(percent)%")
        }
    }

    // MARK: Wings

    private var segmentState = ""

    /// The shell measures the wings again only when a segment shows, hides or changes width: a
    /// wider value placed in the old wing would not fit beside the camera, and the shell would drop
    /// the whole cluster. A value of the same width only redraws.
    private func refreshSegments(notify: Bool = true) {
        var signature = ""
        for kind in Kind.allCases {
            let (text, symbol, shown) = segmentContent(kind)
            var width: CGFloat = 0
            for view in segments[kind]?.allObjects ?? [] {
                view.update(text: text, symbol: symbol, shown: shown)
                width = max(width, view.textWidth)
            }
            signature += shown ? "\(Int(width))," : "-,"
        }
        let (clock, _, clockShown) = segmentContent(.clock), (cpu, _, cpuShown) = segmentContent(.cpu)
        clockState.set(clockShown, clock)
        cpuHigh.set(cpuShown && cpuIsHigh, L.t("stats.cpu").uppercased() + " " + cpu)
        let state = battery.state
        batteryLow.set(settings.wingBattery && (state.map { $0.percent <= 20 && !$0.charging } ?? false), state.map { "\($0.percent)%" } ?? "")
        batteryLow.detailChanged?()
        guard signature != segmentState else { return }
        segmentState = signature
        if notify { context.shell?.segmentsChanged() }
    }

    /// Never substitute memory for a hidden battery. Only a machine known to have no battery uses memory.
    var pillLevel: PillLevel? {
        let fraction: Double
        if let power = battery.state {
            guard settings.wingBattery else { return nil }
            fraction = Double(power.percent) / 100
        } else {
            guard battery.noBattery, settings.wingMemory, let sample, sample.memoryTotal > 0 else { return nil }
            fraction = floor(100 * Double(sample.memoryUsed) / Double(sample.memoryTotal)) / 100
        }
        return PillLevel(fraction, cpu: settings.wingCPU ? sample?.cpu : nil)
    }

    private func segmentContent(_ kind: Kind) -> (String, String?, Bool) {
        switch kind {
        case .cpu: return (SystemStats.percentText(sample?.cpu), nil, settings.wingCPU && sample != nil)
        case .memory:
            let percent = sample.map { $0.memoryTotal > 0 ? Double($0.memoryUsed) / Double($0.memoryTotal) * 100 : 0 }
            return (SystemStats.percentText(percent), nil, settings.wingMemory && sample != nil)
        case .gpu: return (SystemStats.percentText(sample?.gpu), nil, settings.wingGPU && sample?.gpu != nil)
        case .network:
            guard settings.wingNetwork, sample?.download != nil else { return ("", nil, false) }
            return ("↓\(SystemStats.shortRate(sample?.download)) ↑\(SystemStats.shortRate(sample?.upload))", nil, true)
        case .battery:
            guard let state = battery.state else { return ("", nil, false) }
            return ("\(state.percent)%", SystemStats.batterySymbol(percent: state.percent, charging: state.charging), settings.wingBattery)
        case .clock: return (settings.wingClock ? Self.clockFormat.string(from: Date()) : "", nil, settings.wingClock)
        }
    }

    private static let clockFormat: DateFormatter = {
        let formatter = DateFormatter()
        formatter.timeStyle = .short
        return formatter
    }()

    // MARK: Settings

    private func makeSettings() -> NSView {
        let width = SettingsController.contentWidth
        func toggle(_ title: String, _ detail: String, _ target: String, _ key: WritableKeyPath<StatsSettings, Bool>, id: String? = nil) -> NSView {
            let control = ActionSwitch(title, value: settings[keyPath: key]) { [weak self] value in Analytics.setting(target, enabled: value); self?.set { $0[keyPath: key] = value } }
            if let id { control.identifier = NSUserInterfaceItemIdentifier(id) }
            return settingsRow(title, detail: detail, control: control, width: width)
        }
        let wings = settingsGroup([
            toggle("CPU", L.t("stats.cpu.hint"), "stats_cpu", \.wingCPU),
            toggle(L.t("stats.memory"), L.t("stats.memory.hint"), "stats_memory", \.wingMemory),
            toggle("GPU", L.t("stats.gpu.hint"), "stats_gpu", \.wingGPU),
            toggle(L.t("stats.network"), L.t("stats.network.hint"), "stats_network", \.wingNetwork),
            toggle(L.t("stats.battery"), L.t("stats.battery.hint"), "stats_battery", \.wingBattery),
            toggle(L.t("stats.clock"), L.t("stats.clock.hint"), "stats_clock", \.wingClock)
        ], header: L.t("stats.settings.beside-the-notch"),
        footer: L.t("stats.settings.while-the-panel-is-closed-stats"), width: width)
        // Only a computer with a battery gets battery peeks; one read tells, also while nothing watches.
        if battery.state == nil { battery.refresh() }
        guard battery.state != nil else { return wings }
        let peeks = settingsGroup([
            toggle(L.t("stats.show-when-plugged-in-or-unplugged"), L.t("stats.show-when-plugged-in-or-unplugged.hint"), "stats_power_peek", \.powerPeek, id: "stats-power-peek"),
            toggle(L.t("stats.warn-when-the-battery-is-low"), L.t("stats.warn-when-the-battery-is-low.hint"), "stats_low_battery", \.lowBattery, id: "stats-low-battery")
        ], header: L.t("stats.battery"), width: width)
        return column([wings, peeks], spacing: 22)
    }
}

// MARK: - Views

private final class StatSegmentView: NSStackView {
    private let icon = NSImageView()
    private let text = LiveText(size: 12, weight: .semibold, color: Palette.textSecondary, font: .rounded(12, weight: .semibold, monospacedDigits: true), uniformDigits: true)
    private var symbolName: String?
    /// The value assistive tech last got, so an unchanged one is not set again.
    private var spoken: String?
    /// The text's width with no value wider than its minimum.
    private let minimum: CGFloat

    /// The text's width in the wing: its minimum, or the value's measured width when that is wider.
    /// Reads the value's cached size, so it costs no layout pass.
    var textWidth: CGFloat { max(minimum, text.intrinsicContentSize.width) }

    init(kind: StatsModule.Kind) {
        // Fixed minimum widths so changing digits rarely resize the wings.
        minimum = kind == .network ? 78 : kind == .clock ? 38 : 28
        super.init(frame: .zero)
        orientation = .horizontal
        spacing = 3
        detachesHiddenViews = true
        let names: [StatsModule.Kind: String] = [.cpu: "CPU", .memory: "RAM", .gpu: "GPU"]
        if let name = names[kind] {
            let tag = line(name, size: 9, weight: .bold, color: Palette.textTertiary)
            addArrangedSubview(tag)
        }
        icon.contentTintColor = Palette.textTertiary
        icon.setAccessibilityElement(false)
        text.widthAnchor.constraint(greaterThanOrEqualToConstant: minimum).isActive = true
        [icon, text].forEach(addArrangedSubview)
        icon.isHidden = true
        identifier = NSUserInterfaceItemIdentifier("stats-" + kind.rawValue)
        setAccessibilityElement(true)
        setAccessibilityRole(.staticText)
        setAccessibilityLabel(Self.name(kind))
        isHidden = true
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    /// What assistive tech calls the stat.
    private static func name(_ kind: StatsModule.Kind) -> String {
        switch kind {
        case .cpu: return L.t("stats.cpu")
        case .memory: return L.t("stats.memory")
        case .gpu: return L.t("stats.gpu")
        case .network: return L.t("stats.network")
        case .battery: return L.t("stats.battery")
        case .clock: return L.t("stats.clock")
        }
    }

    func update(text value: String, symbol: String?, shown: Bool) {
        // A hidden segment gets no text or image; they are set when it shows.
        guard shown else {
            if !isHidden { isHidden = true }
            return
        }
        guard text.stringValue != value || symbol != symbolName || isHidden else { return }
        text.stringValue = value
        if symbol != symbolName {
            symbolName = symbol
            icon.image = symbol.flatMap { NSImage(systemSymbolName: $0, accessibilityDescription: nil)?.withSymbolConfiguration(.init(pointSize: 11, weight: .semibold)) }
            icon.isHidden = symbol == nil
        }
        if isHidden { isHidden = false }
        if spoken != value {
            spoken = value
            setAccessibilityValue(value)
        }
    }
}

private final class StatsCardView: NSView, SegmentDetailContent {
    private let cpu = StatRow(title: "CPU", bar: true)
    private let memory = StatRow(title: "RAM", bar: true)
    private let gpu = StatRow(title: "GPU", bar: false)
    private let network = StatRow(title: "NET", bar: false)

    init() {
        super.init(frame: .zero)
        let stack = column([cpu, memory, gpu, network], spacing: 8)
        embed(stack, in: self, inset: 0)
        for view in [cpu, memory, gpu, network] { view.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true }
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    @discardableResult
    func emphasize(_ detail: String?) -> Bool {
        let rows = [("cpu", cpu), ("memory", memory), ("gpu", gpu), ("network", network)]
        guard detail == nil || rows.contains(where: { $0.0 == detail }) else { return false }
        for (id, row) in rows { row.emphasized = id == detail }
        return true
    }

    func update(_ sample: StatsSample?, gpuAvailable: Bool) {
        cpu.set(SystemStats.percentText(sample?.cpu), progress: sample?.cpu.map { $0 / 100 })
        if let sample, sample.memoryTotal > 0 {
            memory.set(SystemStats.memoryText(used: sample.memoryUsed, total: sample.memoryTotal), progress: Double(sample.memoryUsed) / Double(sample.memoryTotal))
        } else { memory.set("--", progress: nil) }
        gpu.set(gpuAvailable ? SystemStats.percentText(sample?.gpu) : L.t("stats.n-a"), progress: nil)
        network.set(sample?.download == nil ? "--" : "↓ \(SystemStats.rateText(sample?.download))  ↑ \(SystemStats.rateText(sample?.upload))", progress: nil)
    }
}

private final class StatRow: NSView {
    private let value = line("--", size: 12, weight: .medium, color: Palette.textPrimary)
    private let bar: ProgressBar?
    var emphasized = false {
        didSet {
            guard emphasized != oldValue else { return }
            wantsLayer = true
            layer?.backgroundColor = emphasized ? Palette.accentSoft.cgColor : nil
            layer?.cornerRadius = 4
            value.textColor = emphasized ? Palette.accent : Palette.textPrimary
            setAccessibilityHelp(emphasized ? L.t("stats.selected-metric") : nil)
            setAccessibilitySelected(emphasized)
        }
    }

    init(title: String, bar hasBar: Bool) {
        bar = hasBar ? ProgressBar() : nil
        super.init(frame: .zero)
        let name = line(title, size: 11, weight: .semibold, color: Palette.textTertiary)
        name.widthAnchor.constraint(equalToConstant: 32).isActive = true
        value.font = .rounded(12, weight: .medium, monospacedDigits: true)
        value.alignment = .right
        var top: [NSView] = [name, spacer(), value]
        if !hasBar { top = [name, value]; value.alignment = .left }
        let header = row(top, spacing: 6)
        let stack = column(bar.map { [header, $0] } ?? [header], spacing: 4)
        embed(stack, in: self, inset: 0, fill: true)
        header.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true
        bar?.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true
        bar?.isHidden = true
        setAccessibilityElement(true)
        setAccessibilityRole(.staticText)
        setAccessibilityLabel(title)
        identifier = NSUserInterfaceItemIdentifier("system-metric-" + title.lowercased())
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    func set(_ text: String, progress: Double?) {
        if value.stringValue != text { value.stringValue = text }
        setAccessibilityValue(text)
        guard let bar else { return }
        bar.isHidden = progress == nil
        if let progress { bar.set(progress: CGFloat(progress), animated: true) }
    }
}
