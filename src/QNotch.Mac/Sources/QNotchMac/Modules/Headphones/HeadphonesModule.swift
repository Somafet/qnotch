import AppKit
import QNotchMacCore

extension Notification.Name {
    /// The shell's game mode turned on or off.
    static let qnotchGameModeChanged = Notification.Name("dev.qnotch.game-mode")
}

/// Battery and connection of Bluetooth headphones, with AirPods detail (spec/headphones.md). Off by
/// default: turning it on asks for Bluetooth access. Headsets are event driven (IOBluetooth connect
/// and disconnect); the AirPods broadcast scan runs only while it can matter (`updateScan`).
final class HeadphonesModule: NotchModule {
    private var context: ModuleContext!
    private(set) var settings = HeadphonesSettings()
    private(set) var state = HeadphonesState()
    private var plan = HeadphonesPeekPlan()
    private(set) var access = HeadphonesAccess.Status.notAsked
    /// Bluetooth power: nil until known.
    private(set) var bluetoothOn: Bool?
    private var devices: BluetoothHeadsets?
    private var scanner: AirPodsScanner?
    private var osReadings: [DeviceReading] = []
    /// Headsets the debug channel connected.
    private var simulated: [DeviceReading] = []
    private var shown: (id: String, kind: HeadphonesPeekPlan.Kind, handle: PeekHandle)?
    private var pendingLow: [String: Int] = [:]
    private var expiry: Timer?
    /// Ends the shown peek: the module owns its length, so a connected peek can become a case-open one.
    private var peekEnd: DispatchWorkItem?
    private var observers: [(NotificationCenter, NSObjectProtocol)] = []
    private var locked = false, asleep = false
    private(set) var scanWanted = false
    private let cards = NSHashTable<HeadphonesCardView>.weakObjects()
    private let sections = NSHashTable<HeadphonesSettingsView>.weakObjects()

    func initialize(_ context: ModuleContext) {
        self.context = context
        settings = context.settings.load("headphones", default: HeadphonesSettings())
        context.registries.cards.register(ViewContribution(id: "headphones", title: L.t("headphones.name"), order: 26, symbol: "headphones") { [unowned self] in
            let card = HeadphonesCardView(module: self)
            self.cards.add(card)
            return card
        })
        context.registries.settingsSections.register(ViewContribution(id: "headphones", title: L.t("headphones.name"), order: 57,
                                                                      symbol: "headphones", tint: .systemBlue) { [unowned self] in
            let view = HeadphonesSettingsView(module: self)
            self.sections.add(view)
            return view
        })
        if Runtime.diagnostics { seedDemo(); return }
        observe()
        refreshAccess()
    }

    func setVisibility(panel: Bool, activeTab: String) {}

    func systemDidWake() {
        asleep = false
        devices?.read()
        updateScan()
    }

    func stop() {
        observers.forEach { $0.0.removeObserver($0.1) }
        observers = []
        devices?.stop(); devices = nil
        scanner?.stop(); scanner = nil
        expiry?.invalidate(); expiry = nil
        peekEnd?.cancel(); peekEnd = nil
        shown?.handle.end(); shown = nil
    }

    // MARK: Bluetooth

    private func observe() {
        let center = NotificationCenter.default, workspace = NSWorkspace.shared.notificationCenter, distributed = DistributedNotificationCenter.default()
        func add(_ center: NotificationCenter, _ name: Notification.Name, _ body: @escaping (HeadphonesModule) -> Void) {
            observers.append((center, center.addObserver(forName: name, object: nil, queue: .main) { [weak self] _ in self.map(body) }))
        }
        add(center, .headphonesAccessChanged) { $0.refreshAccess() }
        add(center, .qnotchGameModeChanged) { $0.updateScan() }
        add(workspace, NSWorkspace.willSleepNotification) { $0.asleep = true; $0.updateScan() }
        // A display that is only asleep keeps the scan: people listen with the screen off.
        add(workspace, NSWorkspace.sessionDidResignActiveNotification) { $0.locked = true; $0.updateScan() }
        add(workspace, NSWorkspace.sessionDidBecomeActiveNotification) { $0.locked = false; $0.updateScan() }
        add(distributed, Notification.Name("com.apple.screenIsLocked")) { $0.locked = true; $0.updateScan() }
        add(distributed, Notification.Name("com.apple.screenIsUnlocked")) { $0.locked = false; $0.updateScan() }
        // The app comes forward after the user answered in System Settings.
        add(center, NSApplication.didBecomeActiveNotification) { $0.refreshAccess() }
    }

    /// Reads the access state (never prompts) and starts Bluetooth once it is granted.
    func refreshAccess() {
        guard !Runtime.diagnostics else { return }
        let next = HeadphonesAccess.status
        let changed = next != access
        access = next
        if access == .allowed, devices == nil { startBluetooth() }
        if changed { refreshViews() }
    }

    private func startBluetooth() {
        let scanner = AirPodsScanner()
        scanner.powerChanged = { [weak self] on in
            guard let self else { return }
            self.bluetoothOn = on
            if on == true { self.devices?.read() }
            self.updateScan()
            self.refreshViews()
        }
        scanner.received = { [weak self] broadcast, rssi, sender in self?.receive(broadcast, rssi: rssi, sender: sender) }
        scanner.start()
        self.scanner = scanner
        let devices = BluetoothHeadsets()
        devices.changed = { [weak self] readings in
            self?.osReadings = readings
            self?.merge()
        }
        self.devices = devices
        devices.start()
    }

    /// The scan runs only while all of these hold (spec, When it watches).
    private func updateScan() {
        let want = access == .allowed && bluetoothOn == true && state.hasAirPods
            && (settings.showCase || state.airPodsConnected)
            && context.shell?.gameActive != true && !locked && !asleep
        scanWanted = want
        scanner?.setScanning(want, threshold: Headphones.rssiThreshold)
    }

    private func merge() {
        handle(state.apply(osReadings + simulated, now: Date()))
    }

    private func receive(_ broadcast: Broadcast, rssi: Int, sender: String) {
        let events = state.apply(broadcast, rssi: rssi, sender: sender, now: Date())
        handle(events)
        scheduleExpiry()
    }

    /// What a broadcast said goes 2 minutes after the last counted one, connected or not, on a timer.
    private func scheduleExpiry() {
        expiry?.invalidate(); expiry = nil
        guard let due = state.nextExpiry else { return }
        let timer = Timer(fire: due.addingTimeInterval(0.5), interval: 0, repeats: false) { [weak self] _ in
            guard let self else { return }
            self.expiry = nil
            self.handle(self.state.expire(now: Date()))
            self.scheduleExpiry()
        }
        timer.tolerance = 5
        RunLoop.main.add(timer, forMode: .common)
        expiry = timer
    }

    // MARK: Peeks

    private func handle(_ events: [HeadphonesState.Event]) {
        let now = Date()
        for event in events {
            if case .lidClosed(let id) = event, let shown, shown.id == id, shown.kind == .caseOpen { shown.handle.end() }
            let decision = plan.decide(event, settings: settings, isShowing: { [weak self] id in self?.isShowing(id) == true }, now: now)
            switch decision {
            case .show(let kind):
                if case .lowBattery(let id, _) = event { pendingLow[id] = nil }
                showPeek(kind, id: Self.headsetID(of: event))
            case .become(let kind):
                // The lid opened now: the peek lasts the case-open time from here.
                if let current = shown { shown = (current.id, kind, current.handle) }
                updatePeek()
                endPeek(after: kind == .caseOpen ? Headphones.caseSeconds : Headphones.peekSeconds)
            case .update:
                updatePeek()
                if case .lowBattery(let id, let threshold) = event { deferLow(id, threshold) }
            case .nothing:
                if case .lowBattery(let id, let threshold) = event, settings.lowBattery { deferLow(id, threshold) }
            }
        }
        updateScan()
        refreshViews()
    }

    private static func headsetID(of event: HeadphonesState.Event) -> String {
        switch event {
        case .connected(let id), .lidOpened(let id), .lidClosed(let id), .levels(let id), .lowBattery(let id, _): return id
        }
    }

    private func isShowing(_ id: String) -> Bool { shown.map { $0.id == id && !$0.handle.ended } ?? false }

    /// A low-battery warning that came within another peek's 10 seconds shows once they are over.
    private func deferLow(_ id: String, _ threshold: Int) {
        pendingLow[id] = min(pendingLow[id] ?? threshold, threshold)
        DispatchQueue.main.asyncAfter(deadline: .now() + Headphones.peekWindow + 0.1) { [weak self] in
            guard let self, let threshold = self.pendingLow.removeValue(forKey: id),
                  let headset = self.state.headset(id), headset.connected,
                  let percent = headset.battery.percent, percent < threshold, !headset.battery.charging else { return }
            if case .show(let kind) = self.plan.decide(.lowBattery(id, threshold), settings: self.settings, isShowing: { _ in false }, now: Date()) {
                self.showPeek(kind, id: id)
            }
        }
    }

    static func symbol(for headset: Headset) -> String {
        guard headset.kind == .airpods, let product = headset.productId else { return "headphones" }
        let name: String
        switch product {
        case 0x200E, 0x2014, 0x2024, 0x2027: name = "airpodspro"
        case 0x200A, 0x201F, 0x202D: name = "airpodsmax"
        case 0x2002, 0x200F, 0x2013, 0x2019, 0x201B, 0x2030, 0x2036: name = "airpods"
        default: name = "headphones"
        }
        return NSImage(systemSymbolName: name, accessibilityDescription: nil) == nil ? "headphones" : name
    }

    @discardableResult
    func showPeek(_ kind: HeadphonesPeekPlan.Kind, id: String) -> Bool {
        guard let headset = state.headset(id), let shell = context.shell else { return false }
        let warning: Bool
        if case .lowBattery = kind { warning = true } else { warning = false }
        let seconds = kind == .caseOpen ? Headphones.caseSeconds : Headphones.peekSeconds
        // The connected peek's icon is in the primary text colour, with a battery ring when the level is known.
        let tint: NSColor = warning ? .systemOrange : kind == .connected ? Palette.textPrimary : Palette.accent
        guard let handle = shell.peek(symbol: Self.symbol(for: headset), tint: tint, leading: headset.name,
                                      trailing: HeadphonesText.peek(kind, headset), gauge: Self.gauge(kind, headset), seconds: nil) else { return false }
        shown = (id, kind, handle)
        endPeek(after: seconds)
        return true
    }

    private func endPeek(after seconds: TimeInterval) {
        peekEnd?.cancel()
        guard let handle = shown?.handle else { return }
        let work = DispatchWorkItem { [weak handle] in handle?.end() }
        peekEnd = work
        DispatchQueue.main.asyncAfter(deadline: .now() + seconds, execute: work)
    }

    private func updatePeek() {
        guard let shown, !shown.handle.ended, let headset = state.headset(shown.id) else { return }
        context.shell?.updatePeek(shown.handle, leading: headset.name, trailing: HeadphonesText.peek(shown.kind, headset),
                                  gauge: Self.gauge(shown.kind, headset))
    }

    private static func gauge(_ kind: HeadphonesPeekPlan.Kind, _ headset: Headset) -> PeekGauge? {
        HeadphonesText.gauge(kind, headset).map { PeekGauge(level: $0.level, charging: $0.charging) }
    }

    // MARK: Settings

    func set(_ change: (inout HeadphonesSettings) -> Void) {
        change(&settings)
        context.settings.save("headphones", settings)
        updateScan()
    }

    private func refreshViews() {
        cards.allObjects.forEach { $0.reload() }
        sections.allObjects.forEach { $0.reload() }
    }

    /// What replaces the card's rows, if anything (spec, Home card).
    enum CardState: Equatable { case needsAccess(denied: Bool), bluetoothOff, nonePaired, rows }

    var cardState: CardState {
        if access != .allowed { return .needsAccess(denied: access == .denied) }
        if bluetoothOn == false { return .bluetoothOff }
        if state.headsets.isEmpty { return .nonePaired }
        return .rows
    }

    // MARK: Diagnostics

    /// Demo data for snapshots and the smoke test: no Bluetooth, no access asked.
    private func seedDemo() {
        access = .allowed
        bluetoothOn = true
        state = Self.demoState()
        plan.reset()
    }

    static func demoState() -> HeadphonesState {
        var airpods = Headset(id: "demo-airpods", name: "AirPods Pro", connected: true, kind: .airpods, productId: 0x2014)
        airpods.left = Level(percent: 80); airpods.right = Level(percent: 70); airpods.case = Level(percent: 40, charging: true)
        airpods.inEarLeft = true; airpods.inEarRight = true; airpods.lidOpen = false; airpods.exact = true
        airpods.lastConnected = Date()
        let sony = Headset(id: "demo-sony", name: "WH-1000XM5", connected: false, kind: .generic)
        return HeadphonesState(headsets: [airpods, sony])
    }

    /// The smoke test starts each case from the demo headsets, with no peek history.
    func resetDemo() {
        shown?.handle.end(); shown = nil
        simulated = []
        pendingLow = [:]
        state = Self.demoState()
        plan.reset()
        refreshViews()
    }

    /// The case-open peek of the demo AirPods (`peek-headphones.png`).
    func showDemoCasePeek() -> Bool { showPeek(.caseOpen, id: "demo-airpods") }

    /// The connected peek of the demo AirPods, its ring at the lower pod (`peek-headphones-connected.png`).
    func showDemoConnectedPeek() -> Bool { showPeek(.connected, id: "demo-airpods") }

    /// The debug channel and the smoke test: one fixture broadcast through the scan's path. `sender` stands
    /// for the advertiser, so two calls can be two pairs. Returns whether the broadcast passed the checks.
    @discardableResult
    func feed(fixture name: String, rssi: Int, sender: String = "debug") throws -> Bool {
        guard let payload = Self.fixtures()[name] else { throw DebugCommands.Failure("no headphones fixture \(name); fixtures: " + Self.fixtures().keys.sorted().joined(separator: ", ")) }
        guard let broadcast = ProximityPairing.parse(payload) else { return false }
        let events = state.apply(broadcast, rssi: rssi, sender: sender, now: Date())
        let counted = state.lastCounted
        handle(events)
        scheduleExpiry()
        return counted
    }

    /// The debug channel and the smoke test: a headset connects; with `product`, an AirPods of that model.
    func simulateConnect(name: String, battery: Int?, product: UInt16? = nil) {
        let id = "debug-" + name
        simulated.removeAll { $0.id == id }
        simulated.append(DeviceReading(id: id, name: name, connected: true, vendorId: product == nil ? nil : ProximityPairing.appleCompanyID,
                                       productId: product, single: battery))
        // A simulated connect is a connect, even before Bluetooth gave the first (seeding) reading.
        if !state.seeded { handle(state.apply(osReadings, now: Date())) }
        let readings = Runtime.diagnostics ? Self.demoReadings(state) + simulated : osReadings + simulated
        handle(state.apply(readings, now: Date()))
        updateScan()
    }

    /// The demo headsets as readings, so a simulated connect keeps them.
    private static func demoReadings(_ state: HeadphonesState) -> [DeviceReading] {
        state.headsets.filter { !$0.id.hasPrefix("debug-") }.map { headset in
            DeviceReading(id: headset.id, name: headset.name, connected: headset.connected,
                          vendorId: headset.kind == .airpods ? ProximityPairing.appleCompanyID : nil, productId: headset.productId,
                          single: headset.single.percent, left: headset.left.percent, right: headset.right.percent, case: headset.case.percent)
        }
    }

    /// Fixture payloads by case name: the app's copy, else the repository's (a development build).
    static func fixtures() -> [String: [UInt8]] {
        let bundled = Bundle.main.url(forResource: "headphones-fixtures", withExtension: "json", subdirectory: "diagnostics")
        let repository = URL(fileURLWithPath: #filePath).deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
            .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
            .appendingPathComponent("tests/fixtures/headphones/proximity-pairing.json")
        guard let url = [bundled, repository].compactMap({ $0 }).first(where: { FileManager.default.fileExists(atPath: $0.path) }),
              let root = (try? JSONSerialization.jsonObject(with: Data(contentsOf: url))) as? [String: Any],
              let cases = root["cases"] as? [[String: Any]] else { return [:] }
        var result: [String: [UInt8]] = [:]
        for item in cases {
            if let name = item["name"] as? String, let hex = item["payload"] as? String, let bytes = ProximityPairing.hexBytes(hex) { result[name] = bytes }
        }
        return result
    }
}
