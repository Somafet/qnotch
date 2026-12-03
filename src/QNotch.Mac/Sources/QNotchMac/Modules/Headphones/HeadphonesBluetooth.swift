import AppKit
import CoreBluetooth
import IOBluetooth
import QNotchMacCore

extension Notification.Name {
    /// Bluetooth access was answered (or asked for) somewhere: the tour, Settings, the card.
    static let headphonesAccessChanged = Notification.Name("dev.qnotch.headphones.access")
}

/// Bluetooth access (spec/headphones.md, Welcome tour and Bluetooth access). Reading the status never
/// prompts. Asking does, once: only when the user turns the feature on, or presses Allow. IOBluetooth
/// blocks until the prompt is answered, so nothing Bluetooth runs before access is granted.
enum HeadphonesAccess {
    enum Status: Equatable { case notAsked, denied, allowed }

    static var status: Status {
        switch CBManager.authorization {
        case .allowedAlways: return .allowed
        case .notDetermined: return .notAsked
        default: return .denied
        }
    }

    /// Keeps the asking manager alive until macOS answers.
    private static var asking: Asker?

    /// The OS prompt when access was never asked; never in a diagnostics run. Shows over the current window.
    static func request() {
        guard !Runtime.diagnostics, status == .notAsked, asking == nil else { return }
        asking = Asker()
    }

    /// The card's and the section's action: Allow asks, Open System Settings opens Privacy, Bluetooth.
    static func act() {
        Analytics.record("headphones", "allow_bluetooth")
        if status == .notAsked { return request() }
        openPrivacy()
    }

    static func openPrivacy() {
        if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Bluetooth") { NSWorkspace.shared.open(url) }
    }

    static func openBluetoothSettings() {
        Analytics.record("headphones", "open_bluetooth_settings")
        let urls = ["x-apple.systempreferences:com.apple.BluetoothSettings", "x-apple.systempreferences:com.apple.preferences.Bluetooth"]
        for text in urls { if let url = URL(string: text), NSWorkspace.shared.open(url) { return } }
    }

    private final class Asker: NSObject, CBCentralManagerDelegate {
        private var manager: CBCentralManager?
        override init() {
            super.init()
            manager = CBCentralManager(delegate: self, queue: .main, options: [CBCentralManagerOptionShowPowerAlertKey: false])
        }
        func centralManagerDidUpdateState(_ central: CBCentralManager) {
            guard CBManager.authorization != .notDetermined else { return }
            NotificationCenter.default.post(name: .headphonesAccessChanged, object: nil)
            DispatchQueue.main.async { HeadphonesAccess.asking = nil }
        }
    }
}

// MARK: - Paired headsets (IOBluetooth)

/// Paired Bluetooth audio devices from IOBluetooth: connect and disconnect notifications, no polling.
/// Battery comes from IOBluetoothDevice's private battery properties (checked with `responds(to:)`, so a
/// missing one is unknown, never a crash), with `system_profiler` as a fallback read off the main thread.
/// Only created once Bluetooth access is granted.
final class BluetoothHeadsets: NSObject {
    var changed: (([DeviceReading]) -> Void)?
    private var connectNote: IOBluetoothUserNotification?
    private var disconnectNotes: [String: IOBluetoothUserNotification] = [:]
    private var reread: Timer?
    /// What system_profiler said, by address: product ids and levels IOBluetooth did not give, and when it ran.
    private var profiled: [String: DeviceReading] = [:]
    private var profiledAt = Date.distantPast
    /// When each connected headset connected, as this watcher first saw it: a profile from before then is stale.
    private var connectedSince: [String: Date] = [:]
    private var profiling = false
    private var stopped = false

    func start() {
        stopped = false
        connectNote = IOBluetoothDevice.register(forConnectNotifications: self, selector: #selector(connected(_:device:)))
        read()
        profile()
    }

    func stop() {
        stopped = true
        connectNote?.unregister(); connectNote = nil
        disconnectNotes.values.forEach { $0.unregister() }
        disconnectNotes = [:]
        reread?.invalidate(); reread = nil
    }

    @objc private func connected(_ note: IOBluetoothUserNotification, device: IOBluetoothDevice) {
        guard !stopped, isHeadset(device) else { return }
        let id = device.addressString ?? ""
        connectedSince[id] = Date()
        if disconnectNotes[id] == nil {
            disconnectNotes[id] = device.register(forDisconnectNotification: self, selector: #selector(disconnected(_:device:)))
        }
        read()
        // Many headsets report their level a few seconds after the link comes up.
        DispatchQueue.main.asyncAfter(deadline: .now() + 4) { [weak self] in self?.read(); self?.profileIfNeeded() }
    }

    @objc private func disconnected(_ note: IOBluetoothUserNotification, device: IOBluetoothDevice) {
        note.unregister()
        disconnectNotes[device.addressString ?? ""] = nil
        connectedSince[device.addressString ?? ""] = nil
        read()
    }

    /// Reads every paired headset now (main thread; IOBluetooth's own cached properties, no radio traffic).
    func read() {
        guard !stopped else { return }
        let devices = (IOBluetoothDevice.pairedDevices() as? [IOBluetoothDevice] ?? []).filter(isHeadset)
        let now = Date()
        let readings = devices.map { device -> DeviceReading in
            let id = device.addressString ?? ""
            let known = profiled[id]
            let connected = device.isConnected()
            if connected, connectedSince[id] == nil { connectedSince[id] = now }
            if !connected { connectedSince[id] = nil }
            // Levels from system_profiler count only from a run after this connect, that saw it connected.
            let fresh = connected && known?.connected == true && connectedSince[id].map { profiledAt > $0 } == true ? known : nil
            let number = { (key: String) in Self.number(device, key) }
            var reading = DeviceReading(id: id, name: device.nameOrAddress ?? id, connected: connected,
                                        vendorId: number("vendorID").map { UInt16(truncatingIfNeeded: $0) } ?? known?.vendorId,
                                        productId: number("productID").map { UInt16(truncatingIfNeeded: $0) } ?? known?.productId)
            if connected {
                // 0 from these properties means "not reported".
                func level(_ key: String) -> Int? { number(key).flatMap { $0 > 0 && $0 <= 100 ? $0 : nil } }
                reading.single = level("batteryPercentSingle") ?? level("batteryPercentCombined") ?? fresh?.single
                reading.left = level("batteryPercentLeft") ?? fresh?.left
                reading.right = level("batteryPercentRight") ?? fresh?.right
                reading.case = level("batteryPercentCase") ?? fresh?.case
            }
            if connected, disconnectNotes[id] == nil {
                disconnectNotes[id] = device.register(forDisconnectNotification: self, selector: #selector(disconnected(_:device:)))
            }
            return reading
        }
        // No battery change event: read again once a minute while a headset is connected, never otherwise.
        let anyConnected = readings.contains(where: \.connected)
        if anyConnected, reread == nil {
            let timer = Timer(timeInterval: 60, repeats: true) { [weak self] _ in self?.read(); self?.profileIfNeeded() }
            timer.tolerance = 10
            RunLoop.main.add(timer, forMode: .common)
            reread = timer
        } else if !anyConnected {
            reread?.invalidate(); reread = nil
        }
        changed?(readings)
    }

    /// A connected headset with no level from IOBluetooth: ask system_profiler (off the main thread).
    private func profileIfNeeded() {
        let devices = (IOBluetoothDevice.pairedDevices() as? [IOBluetoothDevice] ?? []).filter { isHeadset($0) && $0.isConnected() }
        let missing = devices.contains { device in
            ["batteryPercentSingle", "batteryPercentCombined", "batteryPercentLeft"].allSatisfy { key in
                !device.responds(to: NSSelectorFromString(key)) || ((device.value(forKey: key) as? NSNumber)?.intValue ?? 0) == 0
            }
        }
        if missing { profile() }
    }

    private func profile() {
        guard !profiling else { return }
        profiling = true
        let started = Date()
        DispatchQueue.global(qos: .utility).async { [weak self] in
            let result = Self.systemProfiler()
            DispatchQueue.main.async {
                guard let self else { return }
                self.profiling = false
                guard !self.stopped, let result else { return }
                self.profiled = Dictionary(result.map { ($0.id, $0) }, uniquingKeysWith: { a, _ in a })
                self.profiledAt = started
                self.read()
            }
        }
    }

    /// `system_profiler SPBluetoothDataType -json`: product ids and levels by address. Nil when it fails.
    static func systemProfiler() -> [DeviceReading]? {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/sbin/system_profiler")
        process.arguments = ["SPBluetoothDataType", "-json", "-detailLevel", "basic"]
        let pipe = Pipe()
        process.standardOutput = pipe
        process.standardError = FileHandle.nullDevice
        do { try process.run() } catch { return nil }
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()
        return parseProfiler(data)
    }

    static func parseProfiler(_ data: Data) -> [DeviceReading]? {
        guard let root = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any],
              let controller = (root["SPBluetoothDataType"] as? [[String: Any]])?.first else { return nil }
        func hex(_ value: Any?) -> UInt16? {
            guard let text = value as? String else { return nil }
            return UInt16(text.hasPrefix("0x") ? String(text.dropFirst(2)) : text, radix: 16)
        }
        func percent(_ value: Any?) -> Int? {
            guard let text = value as? String, let number = Int(text.replacingOccurrences(of: "%", with: "").trimmingCharacters(in: .whitespaces)) else { return nil }
            return number > 0 && number <= 100 ? number : nil
        }
        var readings: [DeviceReading] = []
        for (key, connected) in [("device_connected", true), ("device_not_connected", false)] {
            for entry in controller[key] as? [[String: Any]] ?? [] {
                for (name, value) in entry {
                    guard let props = value as? [String: Any], let address = props["device_address"] as? String else { continue }
                    readings.append(DeviceReading(id: address.replacingOccurrences(of: ":", with: "-").lowercased(), name: name, connected: connected,
                                                  vendorId: hex(props["device_vendorID"]), productId: hex(props["device_productID"]),
                                                  single: percent(props["device_batteryLevelMain"]), left: percent(props["device_batteryLevelLeft"]),
                                                  right: percent(props["device_batteryLevelRight"]), case: percent(props["device_batteryLevelCase"])))
                }
            }
        }
        return readings
    }

    /// Wearable headsets, hands-free devices and headphones, and any AirPods (spec, Devices).
    private func isHeadset(_ device: IOBluetoothDevice) -> Bool {
        let known = profiled[device.addressString ?? ""]
        let vendor = Self.number(device, "vendorID").map { UInt16(truncatingIfNeeded: $0) } ?? known?.vendorId
        let product = Self.number(device, "productID").map { UInt16(truncatingIfNeeded: $0) } ?? known?.productId
        return Headphones.isHeadset(major: Int(device.deviceClassMajor), minor: Int(device.deviceClassMinor), vendor: vendor, product: product)
    }

    /// One of IOBluetoothDevice's private number properties; nil when this macOS doesn't have it.
    private static func number(_ device: IOBluetoothDevice, _ key: String) -> Int? {
        guard device.responds(to: NSSelectorFromString(key)) else { return nil }
        return (device.value(forKey: key) as? NSNumber)?.intValue
    }
}

// MARK: - AirPods broadcast (CoreBluetooth)

/// The Bluetooth power state, and the AirPods proximity-pairing scan while it is wanted. Delegate
/// callbacks run on a utility queue: the first four bytes are checked in place before anything is
/// allocated, repeats of an unchanged broadcast are dropped for a second, and only what passes reaches
/// the main thread.
final class AirPodsScanner: NSObject, CBCentralManagerDelegate {
    /// Main thread: Bluetooth turned on or off (nil while unknown).
    var powerChanged: ((Bool?) -> Void)?
    /// Main thread: one broadcast that passed the first checks, with its signal and sender (the peripheral's
    /// identifier, which rotates with the advertiser's address).
    var received: ((Broadcast, Int, String) -> Void)?
    /// How many advertisements the delegate saw and how many it forwarded (diagnostics; read on the queue).
    private(set) var seen = 0, forwarded = 0

    private let queue = DispatchQueue(label: "dev.qnotch.headphones.scan", qos: .utility)
    private var central: CBCentralManager?
    private var wanted = false
    private var threshold = Headphones.rssiThreshold
    /// Bytes 3–10 of a recent broadcast, mixed with its sender → when it was last forwarded.
    private var recent: [UInt64: TimeInterval] = [:]

    /// `central` and everything else below lives on `queue`.
    func start() {
        queue.async { [self] in
            guard central == nil else { return }
            central = CBCentralManager(delegate: self, queue: queue, options: [CBCentralManagerOptionShowPowerAlertKey: false])
        }
    }

    func stop() {
        queue.async { [self] in
            if central?.isScanning == true { central?.stopScan() }
            central?.delegate = nil
            central = nil
            wanted = false
        }
    }

    var scanning: Bool { queue.sync { central?.isScanning == true } }

    func setScanning(_ on: Bool, threshold: Int) {
        queue.async { [self] in
            wanted = on
            self.threshold = threshold
            apply()
        }
    }

    private func apply() {
        guard let central else { return }
        if wanted, central.state == .poweredOn, !central.isScanning {
            recent = [:]
            // Duplicates: the lid and levels change in later broadcasts from the same address.
            central.scanForPeripherals(withServices: nil, options: [CBCentralManagerScanOptionAllowDuplicatesKey: true])
        } else if (!wanted || central.state != .poweredOn), central.isScanning {
            central.stopScan()
        }
    }

    func centralManagerDidUpdateState(_ central: CBCentralManager) {
        let on: Bool? = central.state == .poweredOn ? true : central.state == .poweredOff ? false : nil
        apply()
        DispatchQueue.main.async { [weak self] in self?.powerChanged?(on) }
    }

    func centralManager(_ central: CBCentralManager, didDiscover peripheral: CBPeripheral, advertisementData: [String: Any], rssi RSSI: NSNumber) {
        seen &+= 1
        guard let data = advertisementData[CBAdvertisementDataManufacturerDataKey] as? Data, ProximityPairing.isCandidate(data) else { return }
        let rssi = RSSI.intValue
        guard rssi != 127, rssi >= threshold else { return }
        let key = data.withUnsafeBytes { (raw: UnsafeRawBufferPointer) -> UInt64 in
            var value: UInt64 = 0
            for index in 5..<13 { value = value << 8 | UInt64(raw[index]) }
            return value ^ UInt64(bitPattern: Int64(peripheral.identifier.hashValue))
        }
        let now = ProcessInfo.processInfo.systemUptime
        if let last = recent[key], now - last < 1 { return }
        if recent.count > 64 { recent = recent.filter { now - $0.value < 10 } }
        recent[key] = now
        guard let broadcast = ProximityPairing.parse(manufacturerData: data) else { return }
        forwarded &+= 1
        let sender = peripheral.identifier.uuidString
        DispatchQueue.main.async { [weak self] in self?.received?(broadcast, rssi, sender) }
    }
}
