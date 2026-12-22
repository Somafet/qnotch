import Foundation
import Network

protocol DeviceAdvertiser: AnyObject {
    var service: NWListener.Service? { get set }
}

extension NWListener: DeviceAdvertiser {}

protocol DeviceBrowser: AnyObject {
    func start(state: @escaping (NWBrowser.State) -> Void, results: @escaping (Set<NWBrowser.Result>) -> Void)
    func cancel()
}

extension NWBrowser: DeviceBrowser {
    func start(state: @escaping (NWBrowser.State) -> Void, results: @escaping (Set<NWBrowser.Result>) -> Void) {
        stateUpdateHandler = { state($0) }
        browseResultsChangedHandler = { found, _ in results(found) }
        start(queue: .main)
    }
}

protocol DeviceDiscovery: AnyObject {
    func start(_ listener: DeviceAdvertiser, id: String, name: String, changed: @escaping ([DevicePeer], Bool) -> Void)
    func stop()
}

struct DeviceNetwork {
    let host: String
    let mask: in_addr_t

    static func interfaces() -> [DeviceNetwork] {
        var first: UnsafeMutablePointer<ifaddrs>?
        guard getifaddrs(&first) == 0 else { return [] }
        defer { freeifaddrs(first) }
        var cursor = first, networks: [DeviceNetwork] = []
        while let entry = cursor {
            defer { cursor = entry.pointee.ifa_next }
            guard entry.pointee.ifa_flags & UInt32(IFF_UP) != 0,
                  let address = entry.pointee.ifa_addr, address.pointee.sa_family == UInt8(AF_INET),
                  let mask = entry.pointee.ifa_netmask else { continue }
            let ip = UnsafeRawPointer(address).load(as: sockaddr_in.self).sin_addr
            let bits = UnsafeRawPointer(mask).load(as: sockaddr_in.self).sin_addr.s_addr
            networks.append(DeviceNetwork(host: String(cString: inet_ntoa(ip)), mask: bits))
        }
        return networks
    }

    static func best(_ hosts: [String], on networks: [DeviceNetwork]) -> String? {
        func rank(_ host: String) -> Int {
            if networks.contains(where: { $0.host == host }) { return 4 }
            if host.hasPrefix("169.254.") { return 3 }
            if host.hasPrefix("100.") { return 2 }
            let address = inet_addr(host)
            return networks.contains { $0.mask != 0 && address & $0.mask == inet_addr($0.host) & $0.mask } ? 0 : 1
        }
        return hosts.filter(DeviceWire.localAddress).min { rank($0) < rank($1) }
    }

    static func hints(_ hosts: [String]) -> [String] {
        var values: [String] = []
        for host in hosts where DeviceWire.localAddress(host) && !host.hasPrefix("127.") && !values.contains(host) {
            values.append(host)
        }
        let preferred = values.filter { !$0.hasPrefix("169.254.") }
        if preferred.isEmpty { return values }
        return preferred.filter { !$0.hasPrefix("100.") } + preferred.filter { $0.hasPrefix("100.") }
    }
}

final class BonjourDiscovery: NSObject, DeviceDiscovery, NetServiceDelegate {
    private static let type = "_qnotch._tcp"
    private let makeBrowser: (NWBrowser.Descriptor) -> DeviceBrowser
    private weak var listener: DeviceAdvertiser?
    private var browser: DeviceBrowser?
    private var denied = false
    private var services: [String: NetService] = [:]
    private var names: [String: String] = [:]
    private var peers: [String: DevicePeer] = [:]
    private var changed: (([DevicePeer], Bool) -> Void)?

    init(makeBrowser: @escaping (NWBrowser.Descriptor) -> DeviceBrowser = { NWBrowser(for: $0, using: .tcp) }) {
        self.makeBrowser = makeBrowser
    }

    static func advertisedName(_ name: String) -> String {
        var result = ""
        for character in name {
            guard result.utf8.count + character.utf8.count <= 200 else { break }
            result.append(character)
        }
        return result
    }

    func start(_ listener: DeviceAdvertiser, id: String, name: String, changed: @escaping ([DevicePeer], Bool) -> Void) {
        self.listener = listener
        self.changed = changed
        let txt = NWTXTRecord(["v": "1", "n": Self.advertisedName(name)])
        let service = NWListener.Service(name: id, type: Self.type, domain: "local.", txtRecord: txt)
        listener.service = service
        browse(id, service: service)
    }

    private func browse(_ id: String, service: NWListener.Service) {
        let browser = makeBrowser(.bonjourWithTXTRecord(type: Self.type, domain: "local."))
        self.browser = browser
        browser.start(state: { [weak self, weak browser] state in
            guard let self, let browser, self.browser === browser else { return }
            switch state {
            case .waiting(.dns(Int32(kDNSServiceErr_PolicyDenied))), .failed(.dns(Int32(kDNSServiceErr_PolicyDenied))):
                if !self.denied {
                    self.denied = true
                    self.listener?.service = nil
                    self.update([:])
                }
                // A waiting browser can resume on Allow. A failed one is terminal.
                if case .failed = state {
                    DispatchQueue.main.asyncAfter(deadline: .now() + 1) { [weak self, weak browser] in
                        guard let self, let browser, self.browser === browser else { return }
                        self.browse(id, service: service)
                    }
                }
            case .ready:
                if self.denied {
                    self.listener?.service = service
                    self.denied = false
                }
                self.publish()
            default: break
            }
        }, results: { [weak self, weak browser] results in
            guard let self, let browser, self.browser === browser, !self.denied else { return }
            var found: [String: String] = [:]
            for result in results {
                guard case let .service(instance, _, _, _) = result.endpoint, instance != id, DeviceWire.validID(instance),
                      case let .bonjour(record) = result.metadata, record.dictionary["v"] == "1",
                      let name = record.dictionary["n"] else { continue }
                let clean = DeviceWire.displayName(name)
                if !clean.isEmpty { found[instance] = clean }
            }
            self.update(found)
        })
    }

    private func update(_ found: [String: String]) {
        for (id, name) in names where found[id] != name {
            services.removeValue(forKey: id)?.stop()
            peers[id] = nil
        }
        names = found
        for id in found.keys where services[id] == nil {
            let service = NetService(domain: "local.", type: Self.type + ".", name: id)
            services[id] = service
            service.delegate = self
            service.resolve(withTimeout: 10)
        }
        publish()
    }

    func netService(_ sender: NetService, didNotResolve errorDict: [String: NSNumber]) {
        retry(sender)
    }

    private func retry(_ sender: NetService) {
        guard services[sender.name] === sender else { return }
        sender.stop()
        DispatchQueue.main.asyncAfter(deadline: .now() + 3) { [weak self, weak sender] in
            guard let sender, self?.services[sender.name] === sender else { return }
            sender.resolve(withTimeout: 10)
        }
    }

    func netServiceDidResolveAddress(_ sender: NetService) {
        guard services[sender.name] === sender, let name = names[sender.name], (1...65535).contains(sender.port) else { return }
        let hosts = (sender.addresses ?? []).compactMap { address -> String? in
            guard address.count >= MemoryLayout<sockaddr_in>.size else { return nil }
            let ip = address.withUnsafeBytes { $0.loadUnaligned(as: sockaddr_in.self) }
            guard ip.sin_family == AF_INET else { return nil }
            return String(cString: inet_ntoa(ip.sin_addr))
        }
        guard let host = DeviceNetwork.best(hosts, on: DeviceNetwork.interfaces()) else { retry(sender); return }
        peers[sender.name] = DevicePeer(id: sender.name, name: name, host: host, port: sender.port)
        publish()
    }

    private func publish() { changed?(peers.values.sorted(by: DevicePeer.ordered), denied) }

    func stop() {
        denied = false
        listener?.service = nil
        listener = nil
        browser?.cancel(); browser = nil
        for service in services.values { service.stop() }
        services.removeAll(); peers.removeAll(); names.removeAll(); changed = nil
    }
}
