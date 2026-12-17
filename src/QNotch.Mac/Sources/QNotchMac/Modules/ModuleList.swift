import AppKit
import QNotchMacCore

/// What a module's one-step setup may use (the welcome tour's Connect step). It runs before the
/// module exists on a fresh install, so it gets the settings store, never the module's providers.
struct ModuleSetupContext {
    let settings: SettingsStore
    /// The running module when the feature is on and the app is running (a tour opened from
    /// Settings), so a choice goes through the same path as Settings. Nil before modules start.
    let running: () -> NotchModule?
}

/// A module the user can turn on or off in Settings, Features.
struct ModuleInfo {
    let id: String
    /// Catalog ids: the name and description are looked up when shown, so the list can be read before the language is set.
    private let titleID: String
    private let detailID: String
    var title: String { L.t(titleID) }
    var detail: String { L.t(detailID) }
    let symbol: String
    let tint: NSColor
    /// The welcome tour's Connect row: its status and action (the tour adds the icon and title).
    /// Static helpers, the settings store and the Keychain only; nil when there is nothing to set up.
    let setup: ((ModuleSetupContext) -> NSView?)?
    /// The tour tile's second line (a catalog id), such as what turning it on asks for.
    private let tourNoteID: String?
    var tourNote: String? { tourNoteID.map { L.t($0) } }
    /// Runs when the user turns the feature on in the tour or Settings, Features (not for a setup code):
    /// where a feature asks for an OS permission, so the prompt follows the choice.
    let turnedOn: (() -> Void)?
    let make: () -> NotchModule

    /// `title`, `detail` and `tourNote` are catalog ids (`L.id`).
    init(id: String, title: String, detail: String, symbol: String, tint: NSColor, tourNote: String? = nil,
         setup: ((ModuleSetupContext) -> NSView?)? = nil, turnedOn: (() -> Void)? = nil, make: @escaping () -> NotchModule) {
        self.id = id; titleID = title; detailID = detail; self.symbol = symbol; self.tint = tint
        tourNoteID = tourNote; self.setup = setup; self.turnedOn = turnedOn; self.make = make
    }
}

enum ModuleList {
    // The only composition file that names a concrete module. Disabled modules aren't created.
    static let all: [ModuleInfo] = [
        ModuleInfo(id: "media", title: L.id("media.module.title"), detail: L.id("media.module.description"),
                   symbol: "music.note", tint: .systemRed) { MediaModule() },
        ModuleInfo(id: "stats", title: L.id("stats.module.title"), detail: L.id("stats.module.description"),
                   symbol: "cpu", tint: .systemTeal) { StatsModule() },
        ModuleInfo(id: "timer", title: L.id("timer.module.title"), detail: L.id("timer.module.description"),
                   symbol: "timer", tint: .systemOrange) { TimerModule() },
        ModuleInfo(id: "volume", title: L.id("volume.module.title"), detail: L.id("volume.module.description"),
                   symbol: "speaker.wave.2.fill", tint: .systemPink) { VolumeModule() },
        ModuleInfo(id: "headphones", title: L.id("headphones.module.title"), detail: L.id("headphones.module.description"),
                   symbol: "headphones", tint: .systemBlue, tourNote: L.id("headphones.tour-note"),
                   turnedOn: { HeadphonesAccess.request() }) { HeadphonesModule() },
        ModuleInfo(id: "search", title: L.id("search.module.title"), detail: L.id("search.module.description"),
                   symbol: "magnifyingglass", tint: .systemBlue) { SearchModule() },
        ModuleInfo(id: "calculator", title: L.id("calculator.module.title"), detail: L.id("calculator.module.description"),
                   symbol: CalculatorModule.symbol, tint: .systemGray) { CalculatorModule() },
        ModuleInfo(id: "note", title: L.id("note.module.title"), detail: L.id("note.module.description"),
                   symbol: "note.text", tint: .systemYellow) { NoteModule() },
        ModuleInfo(id: "colorpicker", title: L.id("colorpicker.module.title"), detail: L.id("colorpicker.module.description"),
                   symbol: "eyedropper", tint: .systemPurple) { ColorPickerModule() },
        ModuleInfo(id: "capture", title: L.id("capture.module.title"), detail: L.id("capture.module.description"),
                   symbol: "mic.fill", tint: .systemGreen) { CaptureModule() },
        ModuleInfo(id: "filetray", title: L.id("filetray.module.title"), detail: L.id("filetray.module.description"),
                   symbol: "tray.full.fill", tint: .systemBlue) { FileTrayModule() },
        ModuleInfo(id: "devices", title: L.id("devices.module.title"), detail: L.id("devices.module.description"),
                   symbol: "desktopcomputer", tint: .systemBlue) { DevicesModule() },
        ModuleInfo(id: "taildrop", title: L.id("taildrop.module.title"), detail: L.id("taildrop.module.description"),
                   symbol: "paperplane.fill", tint: .systemIndigo) { TaildropModule() },
        ModuleInfo(id: "clipboard", title: L.id("clipboard.module.title"), detail: L.id("clipboard.module.description"),
                   symbol: "doc.on.clipboard.fill", tint: .systemIndigo) { ClipboardModule() },
        ModuleInfo(id: "notifications", title: L.id("notifications.module.title"), detail: L.id("notifications.module.description"),
                   symbol: "bell.badge.fill", tint: .systemRed) { NotificationsModule() },
        ModuleInfo(id: "agents", title: L.id("agents.module.title"), detail: L.id("agents.module.description"),
                   symbol: "sparkles", tint: .systemOrange, setup: AgentsModule.setupRow) { AgentsModule() },
        ModuleInfo(id: "weather", title: L.id("weather.module.title"), detail: L.id("weather.module.description"),
                   symbol: "cloud.sun.fill", tint: .systemCyan, setup: WeatherModule.setupRow) { WeatherModule() },
        ModuleInfo(id: "github", title: L.id("github.module.title"), detail: L.id("github.module.description"),
                   symbol: "chart.bar.xaxis", tint: .darkGray, setup: GithubModule.setupRow) { GithubModule() },
        ModuleInfo(id: "ai", title: L.id("ai.module.title"), detail: L.id("ai.module.description"),
                   symbol: "gauge.with.dots.needle.33percent", tint: .systemPurple) { AiModule() },
        ModuleInfo(id: "terminal", title: L.id("terminal.module.title"), detail: L.id("terminal.module.description"),
                   symbol: "terminal", tint: .systemTeal) { TerminalModule() },
        ModuleInfo(id: "scheduled", title: L.id("scheduled.module.title"), detail: L.id("scheduled.module.description"),
                   symbol: "clock.arrow.2.circlepath", tint: .systemBrown) { ScheduledModule() }
    ]

    static let consumerModules = ["usage": "ai", "agents": "agents"]

    static func make(disabled: [String], enabledOptional: [String] = []) -> [NotchModule] {
        all.filter { !disabled.contains($0.id) && (!GeneralSettings.defaultOffModules.contains($0.id) || enabledOptional.contains($0.id)) }.map { $0.make() }
    }
}
