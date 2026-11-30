import AppKit
import QNotchMacCore

/// Detects a game or full-screen app in front of the notch's displays (Windows GameModeController).
/// Event driven: app activation, Space changes and display changes trigger one window-list check
/// (owner and bounds only, which need no Screen Recording permission). Entering waits 250 ms;
/// leaving is immediate. macOS reports no event when another app resizes its own window, so a game
/// that turns borderless full screen without changing Space is noticed at the next activation.
final class GameModeController {
    private let store: SettingsStore
    private(set) var settings: GameModeSettings
    /// The displays the game in front covers.
    private(set) var covered: Set<UInt32> = []
    /// Every display that shows the notch is covered.
    var detected: Bool {
        let shown = displays().keys
        return !shown.isEmpty && shown.allSatisfy(covered.contains)
    }
    /// Displays that step aside on their own, while others still show the notch.
    var steppedAside: Set<UInt32> { override == .auto && !active ? covered : [] }
    var override = GameOverride.auto { didSet { if oldValue != override { changed?() } } }
    var active: Bool { GameClassifier.active(override: override, detected: detected) }
    var changed: (() -> Void)?
    /// The notch's displays in global window-list coordinates (top-left origin).
    var displays: () -> [UInt32: CGRect] = { [:] }
    private var observers: [(NotificationCenter, NSObjectProtocol)] = []
    private var pending: DispatchWorkItem?

    init(store: SettingsStore) {
        self.store = store
        settings = store.load("gamemode", default: GameModeSettings())
        let workspace = NSWorkspace.shared.notificationCenter
        for name in [NSWorkspace.didActivateApplicationNotification, NSWorkspace.activeSpaceDidChangeNotification, NSWorkspace.didTerminateApplicationNotification] {
            observers.append((workspace, workspace.addObserver(forName: name, object: nil, queue: .main) { [weak self] _ in self?.schedule() }))
        }
        let center = NotificationCenter.default
        observers.append((center, center.addObserver(forName: NSApplication.didChangeScreenParametersNotification, object: nil, queue: .main) { [weak self] _ in self?.schedule() }))
    }

    deinit { observers.forEach { $0.0.removeObserver($0.1) } }

    func set(_ change: (inout GameModeSettings) -> Void) { Analytics.setting("game_mode");
        change(&settings)
        store.save("gamemode", settings)
        evaluate(now: true)
        changed?()
    }

    func cycle() { Analytics.record("shell", "game_mode"); Analytics.record("shell", "game_mode"); override = GameClassifier.next(override) }

    func schedule() { evaluate(now: false) }

    private func evaluate(now: Bool) {
        pending?.cancel()
        let next = detect()
        guard next != covered else { return }
        guard !next.isSubset(of: covered), !now else { covered = next; changed?(); return }
        if !covered.isSubset(of: next) { covered.formIntersection(next); changed?() }
        let task = DispatchWorkItem { [weak self] in
            guard let self else { return }
            let next = self.detect()
            guard next != self.covered else { return }
            self.covered = next
            self.changed?()
        }
        pending = task
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.25, execute: task)
    }

    private func detect() -> Set<UInt32> {
        let displays = displays()
        guard let app = NSWorkspace.shared.frontmostApplication, !displays.isEmpty else { return [] }
        let windows = (CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]] ?? [])
            .filter { ($0[kCGWindowOwnerPID as String] as? Int32) == app.processIdentifier && ($0[kCGWindowLayer as String] as? Int) == 0 }
            .compactMap { ($0[kCGWindowBounds as String] as? NSDictionary).flatMap { CGRect(dictionaryRepresentation: $0 as CFDictionary) } }
        let category = app.bundleURL.flatMap { Bundle(url: $0)?.object(forInfoDictionaryKey: "LSApplicationCategoryType") as? String }
        return GameClassifier.covered(bundleID: app.bundleIdentifier, isSelf: app.processIdentifier == ProcessInfo.processInfo.processIdentifier,
                                      windows: windows, displays: displays, settings: settings, category: category)
    }

    var status: String {
        switch (override, active || !steppedAside.isEmpty) {
        case (.on, _): return L.t("settings.gamemode.status-on-forced")
        case (.off, _): return L.t("settings.gamemode.status-off-forced")
        case (.auto, true):
            guard let name = NSWorkspace.shared.frontmostApplication?.localizedName else { return L.t("settings.gamemode.status-on-an-app-is-full-screen") }
            return L.t("settings.gamemode.status-on-is-full-screen", name)
        case (.auto, false): return settings.anyFullScreen ? L.t("settings.gamemode.status-off-no-full-screen-app") : L.t("settings.gamemode.status-off-no-full-screen-game")
        }
    }
}
