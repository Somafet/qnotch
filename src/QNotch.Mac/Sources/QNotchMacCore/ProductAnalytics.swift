import Foundation
import CryptoKit

/// Fixed command catalog: no API accepts arbitrary event properties or user content.
public enum AnalyticsCatalog {
    public static let actions: [String: Set<String>] = [
        "shell": ["open_panel", "close_panel", "select_tab", "open_settings", "quit", "restart", "toggle_pin", "toggle_edit", "game_mode", "move_notch", "resize_card", "reorder_cards", "reorder_tabs", "check_updates", "show_drop_screen"],
        "onboarding": ["next", "back", "skip", "finish", "change_feature", "change_login"],
        "settings": ["change_feature", "change", "import_style", "setup_export", "setup_check", "setup_apply", "choose_photo", "remove_photo", "open_login_items", "choose_sound", "preview_sound"],
        "pomodoro": ["start", "pause", "reset", "set_duration"],
        "media": ["play_pause", "next", "previous", "select_session", "seek"],
        "clipboard": ["copy", "pin", "remove", "clear"],
        "devices": ["add", "pair", "confirm", "cancel_pair", "send_files", "send_text", "cancel_send", "remove", "change"],
        "notes": ["save"],
        "files": ["select", "add", "open", "reveal", "export", "clear", "remove", "share_start", "share_stop", "copy_path", "quick_look", "choose_files", "paste"],
        "search": ["submit", "run_result"],
        "github": ["connect", "disconnect", "refresh", "cancel_connect", "open_authorization", "test_connection"],
        "ai": ["launch", "set_slot", "add_app", "remove_app", "select_account", "rename_account", "refresh", "scan"],
        "agents": ["show", "dismiss", "stop_process", "connect", "disconnect"],
        "notifications": ["reveal_token", "copy_token", "invoke", "dismiss", "clear", "toggle_mute", "send_test", "renew_token"],
        "scheduled": ["pause", "resume", "remove", "reveal", "refresh"],
        "weather": ["select_place", "search", "open_forecast", "refresh"],
        "volume": ["set_volume", "toggle_mute"],
        "headphones": ["allow_bluetooth", "open_bluetooth_settings"],
        "color_picker": ["pick", "copy"],
        "terminal": ["copy", "paste", "submit"]
    ]
    public static let targets: Set<String> = ["hide_from_capture", "notifications_http_port", "agents_claude", "agents_codex", "agents_show_cost", "agents_sound_done", "agents_sound_needs_you", "ai_claude", "ai_codex", "ai_refresh_minutes", "notifications_http_enabled", "notifications_open_on_error", "notifications_quiet_during_calls", "notifications_retention_days", "notifications_sound", "notifications_toast_seconds", "stats_battery", "stats_clock", "stats_cpu", "stats_gpu", "stats_low_battery", "stats_memory", "stats_network", "stats_power_peek", "weather_show_in_pill", "weather_units", "home", "media", "calculator", "github", "clipboard", "ai", "agents", "notes", "files", "notifications", "scheduled", "search", "terminal", "pomodoro", "color_picker", "stats", "capture", "weather", "display", "menu_bar_icon", "hover_delay", "close_delay", "hover_opens_segment", "open_on", "pinned", "accent", "style", "theme_file", "theme_collection", "reduce_motion", "profile_name", "profile_photo", "card_visibility", "tab_visibility", "notch_visibility", "hotkey", "sound", "login", "beta_updates", "automatic_updates", "automatic_install", "game_mode", "game_auto_detect", "game_any_fullscreen", "game_opacity", "game_segment", "game_always", "game_never", "timer_sound", "timer_open_when_done", "clipboard_history", "telemetry", "devices", "devices_address", "devices_again", "devices_clipboard", "devices_nearby", "devices_notes", "devices_receive", "devices_sharing", "taildrop", "volume", "headphones", "headphones_show_connected", "headphones_show_case", "headphones_low_battery"]
    public static let surfaces: Set<String> = ["ui", "hotkey", "gesture", "cli", "tray", "onboarding"]
    public static func accepts(module: String, action: String, surface: String) -> Bool {
        actions[module]?.contains(action) == true && surfaces.contains(surface)
    }
    /// qnotch_active, the lifecycle event (spec/analytics.md): fixed reasons, exits and Mac channels.
    public static let lifecycleReasons: Set<String> = ["launch", "day"]
    public static let previousExits: Set<String> = ["clean", "unclean", "none"]
    public static let channels: Set<String> = ["direct", "source"]
    public static let styles: Set<String> = Set([NotchTheme.defaultStyle, LiquidGlass.style, NotchTheme.customStyle, "collection"] + NotchTheme.builtInStyles)
    /// A style as qnotch_active names it: every place of a collection is `collection`. Nil for anything else, which is never sent.
    public static func style(_ id: String) -> String? {
        NotchTheme.collectionIndex(id) != nil ? "collection" : styles.contains(id) ? id : nil
    }
    /// Native module ids as catalog targets, sorted; unknown ids are dropped.
    public static func moduleTargets(_ ids: [String]) -> [String] {
        let canonical = ["timer": "pomodoro", "filetray": "files", "note": "notes", "colorpicker": "color_picker"]
        return Array(Set(ids.map { canonical[$0] ?? $0 }).filter(targets.contains)).sorted()
    }
}

/// Continuous controls (slider drags, wheel spins, arrow-key runs) count once per gesture: calls closer
/// together than `gap` seconds belong to the same one.
public struct AnalyticsGestures {
    public static let gap: TimeInterval = 1.5
    private var last: [String: TimeInterval] = [:]
    public init() {}
    public mutating func starts(_ key: String, at now: TimeInterval) -> Bool {
        defer { last[key] = now }
        guard let previous = last[key] else { return true }
        return now - previous >= Self.gap
    }
}

/// How the previous run ended, from a one-word local marker: written "running" at launch and
/// "exited" on a normal quit. Only the fixed result is sent.
public enum AnalyticsRunState {
    public static func previousExit(at url: URL) -> String {
        guard let text = try? String(contentsOf: url, encoding: .utf8) else { return "none" }
        switch text.trimmingCharacters(in: .whitespacesAndNewlines) {
        case "running": return "unclean"
        case "exited": return "clean"
        default: return "none"
        }
    }
    @discardableResult public static func mark(_ url: URL, _ state: String) -> Bool {
        do {
            try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
            try Data(state.utf8).write(to: url, options: .atomic)
            return true
        } catch { return false }
    }
}

public struct AnalyticsConfiguration: Decodable {
    public let key: String
    public let host: String
    public init(key: String, host: String = "https://eu.i.posthog.com") { self.key = key; self.host = host }
    public var endpoint: URL? {
        guard !key.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
              let url = URL(string: host), url.scheme == "https", url.host != nil,
              url.user == nil, url.password == nil, url.query == nil, url.fragment == nil else { return nil }
        return url.appendingPathComponent("batch/")
    }
}

public struct AnalyticsIdentity {
    public let distinctID: String, installID: String, source: String
    public static func hash(_ value: String) -> String {
        SHA256.hash(data: Data(value.utf8)).map { String(format: "%02x", $0) }.joined()
    }
    /// Called only after consent/configuration checks and on the first explicit action.
    public static func resolve(directory: URL, environment: [String: String], home: URL = FileManager.default.homeDirectoryForCurrentUser) -> AnalyticsIdentity? {
        let file = directory.appendingPathComponent("analytics-install-id")
        let install: String
        if let value = try? String(contentsOf: file, encoding: .utf8), UUID(uuidString: value) != nil { install = value }
        else {
            install = UUID().uuidString.lowercased()
            do {
                try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
                try Data(install.utf8).write(to: file, options: .atomic)
                try FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: file.path)
            } catch { return nil }
        }
        func read(_ url: URL) -> [String: Any]? {
            guard let size = try? url.resourceValues(forKeys: [.fileSizeKey]).fileSize, size <= 1024 * 1024,
                  let data = try? Data(contentsOf: url) else { return nil }
            return (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
        }
        let codex = environment["CODEX_HOME"].map { URL(fileURLWithPath: $0) } ?? home.appendingPathComponent(".codex")
        let account = (read(codex.appendingPathComponent("auth.json"))?["tokens"] as? [String: Any])?["account_id"] as? String
        let claude = read(home.appendingPathComponent(".claude.json"))?["userID"] as? String
        let selected = account.flatMap { $0.isEmpty ? nil : $0 } ?? claude.flatMap { $0.isEmpty ? nil : $0 }
        return AnalyticsIdentity(distinctID: hash(selected ?? install), installID: hash(install), source: account?.isEmpty == false ? "codex" : claude?.isEmpty == false ? "claude" : "anonymous")
    }
}

private final class AnalyticsNoRedirect: NSObject, URLSessionTaskDelegate {
    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse, newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) { completionHandler(nil) }
}

/// Main-thread owned, memory-only bounded queue. Timers exist only while work is buffered.
public final class ProductAnalytics {
    private struct Pending { let event: [String: Any]; let created: Date; var attempts: Int }
    private let configuration: AnalyticsConfiguration
    private let identityProvider: () -> AnalyticsIdentity?
    private let session: URLSession
    private let version: String
    private var identity: AnalyticsIdentity?
    private var resolving = false
    private enum Staged {
        case action(module: String, action: String, surface: String, target: String?, enabled: Bool?)
        case lifecycle(reason: String, channel: String, modules: [String], style: String?, previousExit: String?)
    }
    private var waiting: [Staged] = []
    private var flushRequested = false
    private var pending: [Pending] = []
    private var timer: Timer?
    private var task: URLSessionDataTask?
    private var generation = 0
    private var retryAfter: Date?
    public private(set) var enabled: Bool
    public var bufferedCount: Int { pending.count + waiting.count }
    public init(configuration: AnalyticsConfiguration, enabled: Bool, version: String,
                session: URLSession? = nil, identity: @escaping () -> AnalyticsIdentity?) {
        self.configuration = configuration; self.enabled = enabled; self.version = version
        let transport = URLSessionConfiguration.ephemeral
        transport.httpShouldSetCookies = false; transport.urlCache = nil; transport.requestCachePolicy = .reloadIgnoringLocalCacheData
        self.session = session ?? URLSession(configuration: transport, delegate: AnalyticsNoRedirect(), delegateQueue: nil); self.identityProvider = identity
    }
    public func setEnabled(_ value: Bool) {
        enabled = value
        if !value {
            generation += 1; timer?.invalidate(); timer = nil; task?.cancel(); task = nil
            pending.removeAll(); waiting.removeAll(); identity = nil; retryAfter = nil; resolving = false; flushRequested = false
        }
    }
    public func capture(module: String, action: String, surface: String = "ui", target: String? = nil, enabled: Bool? = nil) {
        guard self.enabled, configuration.endpoint != nil, AnalyticsCatalog.accepts(module: module, action: action, surface: surface) else { return }
        if let target, !AnalyticsCatalog.targets.contains(target) { return }
        stage(.action(module: module, action: action, surface: surface, target: target, enabled: enabled))
    }
    /// One qnotch_active event: a launch (with previousExit) or a new UTC day while running.
    public func lifecycle(reason: String, channel: String, modules: [String], style: String, previousExit: String? = nil) {
        guard enabled, configuration.endpoint != nil, AnalyticsCatalog.lifecycleReasons.contains(reason),
              AnalyticsCatalog.channels.contains(channel), previousExit.map(AnalyticsCatalog.previousExits.contains) ?? true else { return }
        stage(.lifecycle(reason: reason, channel: channel, modules: AnalyticsCatalog.moduleTargets(modules),
                         style: AnalyticsCatalog.style(style), previousExit: previousExit))
    }
    private func stage(_ staged: Staged) {
        guard let identity else {
            if waiting.count == 1000 { waiting.removeFirst() }
            waiting.append(staged)
            if !resolving {
                resolving = true
                let current = generation, provider = identityProvider
                DispatchQueue.global(qos: .utility).async { [weak self] in
                    let resolved = provider()
                    DispatchQueue.main.async {
                        guard let self, self.enabled, self.generation == current else { return }
                        self.resolving = false; self.identity = resolved
                        let actions = self.waiting; self.waiting.removeAll()
                        guard resolved != nil else { self.flushRequested = false; return }
                        for staged in actions { self.stage(staged) }
                        if self.flushRequested { self.flushRequested = false; self.flush() }
                    }
                }
            }
            return
        }
        guard identity.distinctID.range(of: "^[0-9a-f]{64}$", options: .regularExpression) != nil,
              identity.installID.range(of: "^[0-9a-f]{64}$", options: .regularExpression) != nil,
              ["codex", "claude", "anonymous"].contains(identity.source) else { return }
        var properties: [String: Any] = ["install_id": identity.installID, "identity_source": identity.source,
                "schema_version": 1, "platform": "macos", "app_version": version, "$process_person_profile": false]
        let name: String
        switch staged {
        case let .action(module, action, surface, target, enabled):
            name = "qnotch_action"
            properties["module"] = module; properties["action"] = action; properties["surface"] = surface; properties["outcome"] = "requested"
            if let target { properties["target"] = target }
            if let enabled { properties["enabled"] = enabled }
        case let .lifecycle(reason, channel, modules, style, previousExit):
            name = "qnotch_active"
            properties["reason"] = reason; properties["channel"] = channel; properties["modules"] = modules
            if let style { properties["style"] = style }
            if let previousExit { properties["previous_exit"] = previousExit }
        }
        let event: [String: Any] = ["event": name, "uuid": UUID().uuidString.lowercased(),
            "distinct_id": identity.distinctID, "timestamp": ISO8601DateFormatter().string(from: Date()), "properties": properties]
        if pending.count == 1000 { pending.removeFirst() }
        pending.append(Pending(event: event, created: Date(), attempts: 0))
        if pending.count >= 20, retryAfter == nil { flush() } else { schedule(10) }
    }
    private func schedule(_ delay: TimeInterval) {
        guard timer == nil, task == nil, !pending.isEmpty, enabled else { return }
        timer = Timer.scheduledTimer(withTimeInterval: max(delay, retryAfter?.timeIntervalSinceNow ?? 0), repeats: false) { [weak self] _ in
            self?.timer = nil; self?.flush()
        }
    }
    public func flush() {
        guard enabled, task == nil, let endpoint = configuration.endpoint else { return }
        if resolving { flushRequested = true; return }
        if let retryAfter, retryAfter > Date() { schedule(retryAfter.timeIntervalSinceNow); return }
        retryAfter = nil
        timer?.invalidate(); timer = nil
        pending.removeAll { Date().timeIntervalSince($0.created) >= 1800 }
        guard !pending.isEmpty else { return }
        let count = min(20, pending.count)
        var batch = Array(pending.prefix(count)); pending.removeFirst(count)
        for i in batch.indices { batch[i].attempts += 1 }
        var request = URLRequest(url: endpoint, timeoutInterval: 10)
        request.httpMethod = "POST"; request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.httpBody = try? JSONSerialization.data(withJSONObject: ["api_key": configuration.key, "batch": batch.map { $0.event }])
        let current = generation
        task = session.dataTask(with: request) { [weak self] _, response, error in
            DispatchQueue.main.async {
                guard let self, self.enabled, current == self.generation else { return }
                self.task = nil
                let status = (response as? HTTPURLResponse)?.statusCode ?? 0
                let retry = error != nil || (!(200...299).contains(status) && ![400, 401, 413].contains(status))
                if retry {
                    self.pending.insert(contentsOf: batch.filter { Date().timeIntervalSince($0.created) < 1800 }, at: 0)
                    if self.pending.count > 1000 { self.pending.removeLast(self.pending.count - 1000) }
                }
                let cap = min(300.0, 2 * pow(2, Double(min(8, batch[0].attempts - 1))))
                let delay = retry ? Double.random(in: (cap / 2)...cap) : 10
                self.retryAfter = retry ? Date().addingTimeInterval(delay) : nil
                if !retry && self.pending.count >= 20 { self.flush() } else { self.schedule(delay) }
            }
        }
        task?.resume()
    }
    deinit { timer?.invalidate(); task?.cancel(); session.invalidateAndCancel() }
}
