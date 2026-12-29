import AppKit
import QNotchMacCore

protocol Contribution { var id: String { get }; var order: Int { get } }

struct ShareRoute: Contribution {
    let id: String
    let order: Int
    let targets: () -> [ShareTarget]
}

struct ShareTarget {
    let name: String
    let busy: Bool
    let sendFile: (URL) -> Void
    let sendText: (String, @escaping (String) -> Void) -> Void
}

struct FileInbox: Contribution {
    let id: String
    let order = 0
    let receive: (URL, String) -> Void
}

struct TextInbox: Contribution {
    let id: String
    let order = 0
    let receive: (String, String) -> Bool
}

struct FileTransfer {
    let message: String
    var progress: Double?
    var cancel: (() -> Void)?
}

final class TransferStatus {
    private let views = NSHashTable<TransferStrip>.weakObjects()
    var current: FileTransfer? {
        didSet {
            let progressOnly = oldValue?.message == current?.message && oldValue?.progress != nil && current?.progress != nil
            for strip in views.allObjects where !progressOnly || strip.window?.isVisible == true { strip.refresh() }
        }
    }
    func observe(_ strip: TransferStrip) { views.add(strip) }
}

/// Main-thread text owned by a feature; nil Read means not available/loaded yet.
/// Apply throws when it cannot apply the text, leaving the revision eligible for retry.
final class SharedTextSource: Contribution {
    let id: String
    let order: Int
    let read: () -> String?
    let apply: (String) throws -> Void
    var changed: ((String) -> Void)?
    init(id: String, order: Int, read: @escaping () -> String?, apply: @escaping (String) throws -> Void) {
        self.id = id; self.order = order; self.read = read; self.apply = apply
    }
}

struct ViewContribution: Contribution {
    let id: String
    let title: String
    let order: Int
    /// SF Symbol for tab buttons and the Settings sidebar.
    var symbol = "square.grid.2x2"
    /// Settings sidebar icon background.
    var tint = NSColor.systemGray
    /// Home cards only: default width. Two-column cards also provide a Small layout.
    var span = 1
    let makeView: () -> NSView

    var supportedCardSizes: [HomeCardSize] { HomeCardSize.supported(defaultSpan: span) }
}

/// Module-owned adaptation of a cached Home view; resizing never restarts a provider or session.
protocol HomeCardSizing: AnyObject {
    func setHomeCardSize(_ size: HomeCardSize)
}

/// Optional actions supplied by enabled modules to the menu-bar menu.
struct MenuActionContribution: Contribution {
    let id: String
    let order: Int
    let title: () -> String
    let isOn: () -> Bool
    let run: () -> Void
}

/// A segment can request a highlighted key without giving up its own content or action.
protocol KeySegment: AnyObject {
    var needsAttention: Bool { get }
    var onAccentKey: Bool { get set }
}

enum SegmentSlot { case leading, trailing }

/// Collapsed status content. With a camera housing, leading content sits in the left wing and
/// trailing content in the right wing; a floating pill shows them side by side. A segment shows
/// only while its view is not hidden; call `ModuleShell.segmentsChanged()` after toggling it.
/// Destinations are declared by the contribution, never inferred from module names or wings.
enum SegmentDestination {
    case tab(String)
    case card(String, emphasis: String?, allowsHiddenDetail: Bool)
}

/// Optional card-local emphasis. Nil clears it when this opening/navigation ends.
protocol SegmentDetailContent: AnyObject {
    @discardableResult func emphasize(_ detail: String?) -> Bool
}

struct SegmentContribution: Contribution {
    let id: String
    let order: Int
    let slot: SegmentSlot
    var destination: SegmentDestination? = nil
    var destinationLabel: String? = nil
    let makeView: () -> NSView
}

struct SearchHit {
    let title: String
    let detail: String
    var symbol = "arrow.forward.circle"
    let run: () -> Void
}

struct SearchSource: Contribution {
    let id: String
    let order: Int
    /// Trimmed, nonempty query; inspect in-memory state only. No I/O on keystrokes.
    let find: (String) -> [SearchHit]
}

/// One place dragged files can go: a tile on the drop screen.
struct DropTarget {
    let id: String
    let title: String
    /// Under the title; for a disabled target, the reason it can't take the files.
    var subtitle: String? = nil
    /// SF Symbol.
    let glyph: String
    var enabled = true
    /// Runs after the drop screen has closed; the module decides what shows next.
    let drop: ([URL]) -> Void
}

/// A module's group on the drop screen, shown while a file drag is over the notch.
struct DropSource: Contribution {
    let id: String
    let title: String
    /// SF Symbol for the group heading.
    let glyph: String
    let order: Int
    /// Runs on the main thread while the drop screen shows, again as the drag moves. Filters
    /// in-memory state only: no I/O, network or process spawns. Empty leaves the group out.
    let targets: ([URL]) -> [DropTarget]
}

final class Registry<T: Contribution> {
    private var values: [String: (owner: String?, value: T)] = [:]
    /// The module whose `initialize` is running; its registrations are removed with it.
    var owner: String?
    var changed: (() -> Void)?
    var items: [T] { values.values.map(\.value).sorted { ($0.order, $0.id) < ($1.order, $1.id) } }
    func register(_ value: T) { values[value.id] = (owner, value); changed?() }
    func removeAll() { values.removeAll() }
    func removeAll(owner: String) { values = values.filter { $0.value.owner != owner }; changed?() }
    func ids(owner: String) -> [String] { values.filter { $0.value.owner == owner }.map(\.key) }
    func owner(of id: String) -> String? { values[id]?.owner }
}

/// Mac-local equivalents of the product extension concepts, plus drop sources. No WPF or shared runtime.
final class ModuleRegistries {
    let cards = Registry<ViewContribution>()
    let tabs = Registry<ViewContribution>()
    let segments = Registry<SegmentContribution>()
    let searchSources = Registry<SearchSource>()
    let settingsSections = Registry<ViewContribution>()
    let menuActions = Registry<MenuActionContribution>()
    let dropSources = Registry<DropSource>()
    let consumers = ConsumerRegistry()
    let fileInboxes = Registry<FileInbox>()
    let textInboxes = Registry<TextInbox>()
    let transfers = TransferStatus()
    let shareRoutes = Registry<ShareRoute>()
    let sharedText = Registry<SharedTextSource>()
    /// What a picture theme can show in the pill by itself (spec/picture-themes.md, States).
    let states = Registry<PillState>()
    let providersInUse = Registry<ProvidersInUse>()
    let covers = PictureCovers()
    /// Set by the shell around each module's `initialize`.
    var owner: String? {
        didSet {
            cards.owner = owner; tabs.owner = owner; segments.owner = owner
            searchSources.owner = owner; settingsSections.owner = owner; menuActions.owner = owner
            dropSources.owner = owner
            shareRoutes.owner = owner
            fileInboxes.owner = owner; textInboxes.owner = owner
            sharedText.owner = owner
            states.owner = owner
            providersInUse.owner = owner
        }
    }
    func removeAll(owner: String) {
        cards.removeAll(owner: owner); tabs.removeAll(owner: owner); segments.removeAll(owner: owner)
        searchSources.removeAll(owner: owner); settingsSections.removeAll(owner: owner); menuActions.removeAll(owner: owner)
        dropSources.removeAll(owner: owner)
        shareRoutes.removeAll(owner: owner)
        fileInboxes.removeAll(owner: owner); textInboxes.removeAll(owner: owner)
        sharedText.removeAll(owner: owner)
        states.removeAll(owner: owner)
        providersInUse.removeAll(owner: owner)
    }
    func removeAll() {
        cards.removeAll(); tabs.removeAll(); segments.removeAll()
        searchSources.removeAll(); settingsSections.removeAll(); menuActions.removeAll()
        dropSources.removeAll()
        shareRoutes.removeAll()
        fileInboxes.removeAll(); textInboxes.removeAll()
        sharedText.removeAll()
        states.removeAll()
        providersInUse.removeAll()
    }
}

/// Short, display-only projections of existing segment data. Nothing here starts a provider or a clock.
struct PillSession: Equatable {
    let label: String
    let waiting: Bool, done: Bool
    let status: String
}

struct PillPlayback: Equatable {
    let artwork: NSImage?
    let playing: Bool
    let fraction: Double?
    /// Track length in wall-clock seconds at the current playback rate.
    var seconds: Double?

    func nextStep(for media: ThemePart.Media) -> TimeInterval? {
        let span = Double(abs(media.end - media.start))
        guard playing, span > 0, let seconds, seconds.isFinite, seconds > 0,
              let fraction, fraction.isFinite, fraction >= 0, fraction < 1 else { return nil }
        let next = min(1, (floor(fraction * span) + 1) / span)
        return (next - fraction) * seconds
    }
}

struct PillLevel: Equatable {
    let fraction: Double
    let bubbles: Int

    init?(_ fraction: Double?, cpu: Double?) {
        guard let fraction, fraction.isFinite else { return nil }
        self.fraction = min(1, max(0, fraction))
        bubbles = cpu.flatMap { $0.isFinite ? min(4, 1 + Int(min(100, max(0, $0)) / 25)) : nil } ?? 1
    }
}

/// Something a style can show in the pill by itself, in place of the segments, or answer with a picture (spec/picture-themes.md,
/// States). `id` is one of the contract's states, or the shell's clock. Register it in `initialize` and keep it current with what
/// the module knows already: never read, count or wait for something because of it. While the user hides the module's segments,
/// or the segment that shows the same, it is never true. Main thread only.
final class PillState: Contribution {
    let id: String
    let order = 0 // the contract has the order
    /// SF Symbol for the line.
    let symbol: String
    private(set) var on = false
    /// What the segment says, in its short form. Empty while it is off.
    private(set) var text = ""
    /// `on` or `text` is new.
    var changed: (() -> Void)?
    /// The detail can change independently of the summary (e.g. artwork arrives after the title).
    /// The shell subscribes only when the selected style asks for it.
    var sessions: (() -> [PillSession])?
    var playback: (() -> PillPlayback?)?
    var level: (() -> PillLevel?)?
    var detailChanged: (() -> Void)?
    /// The same state, but for something else: another song.
    var renewed: (() -> Void)?

    init(_ id: String, symbol: String) { self.id = id; self.symbol = symbol }

    func set(_ on: Bool, _ text: String = "") {
        let text = on ? text : ""
        guard on != self.on || text != self.text else { return }
        (self.on, self.text) = (on, text)
        changed?()
    }

    func renew() { renewed?() }
}

/// Which usage providers an agent works for right now, from the feature that follows the agents to the one that shows usage
/// (spec/ai-usage.md, In use). It goes with its owner, so nothing is in use while that feature is off. Main thread only.
final class ProvidersInUse: Contribution {
    let id: String
    let order = 0
    private(set) var ids: Set<String> = []
    var changed: (() -> Void)?

    init(_ id: String) { self.id = id }

    func set(_ ids: Set<String>) {
        guard ids != self.ids else { return }
        self.ids = ids
        changed?()
    }
}

/// A shown peek; `end()` removes it early (e.g. the agent was answered).
final class PeekHandle {
    fileprivate(set) var ended = false
    private let finish: (PeekHandle) -> Void
    init(finish: @escaping (PeekHandle) -> Void) { self.finish = finish }
    func end() {
        guard !ended else { return }
        ended = true
        finish(self)
    }
}

protocol ModuleShell: AnyObject {
    /// Replaces the collapsed status with one line for a moment ("api: Needs you"): `symbol` and
    /// `leading` in the left wing, `trailing` in the right (side by side in a floating pill).
    /// A newer peek replaces the shown one; `seconds` nil keeps it until `end()`. Nothing shows
    /// while the panel is open. For something the user must notice now, never routine updates.
    @discardableResult
    func peek(symbol: String, tint: NSColor, leading: String, trailing: String, seconds: TimeInterval?) -> PeekHandle?
    /// The same with a gauge (a battery ring) in place of the trailing text when `gauge` is set.
    @discardableResult
    func peek(symbol: String, tint: NSColor, leading: String, trailing: String, gauge: PeekGauge?, seconds: TimeInterval?) -> PeekHandle?
    /// Rewrites the text of a peek still on screen, without showing it again (a level that arrived meanwhile).
    func updatePeek(_ handle: PeekHandle, leading: String, trailing: String)
    /// The same, setting or clearing its gauge; a changed level moves the arc.
    func updatePeek(_ handle: PeekHandle, leading: String, trailing: String, gauge: PeekGauge?)
    /// Game mode is on: the notch steps aside. `Notification.Name.qnotchGameModeChanged` follows changes.
    var gameActive: Bool { get }
    func tabVisible(_ id: String) -> Bool
    func selectTab(_ id: String)
    /// Opens Search with the keyboard when its feature is enabled.
    func summonSearch()
    func openSettings()
    /// Opens Settings on a module's section (its `settingsSections` id).
    func openSettings(section: String)
    /// Opens the panel on `tab` without taking the keyboard. If the pointer is elsewhere it closes
    /// again after `linger` seconds. For something the user must see now, never routine updates.
    @discardableResult func tryOpenPanel(tab: String, linger: TimeInterval) -> Bool
    /// While the returned token is alive the panel never auto-closes (pointer leave, outside clicks,
    /// focus loss). Hold one around drags, share pickers, menus and file dialogs.
    func holdOpen() -> AnyObject
    /// Collapses the panel (e.g. before picking from the screen under it) and gives the keyboard
    /// back to the app that had it.
    func closePanel()
    /// Collapses the panel because another app or window takes over now (a session's terminal,
    /// a launched app): no focus is handed back, and hover does not reopen it under the pointer.
    func dismissPanel()
    /// A contributed action changed title or state.
    func actionsChanged()
    /// A segment became visible, hidden, or changed width.
    func segmentsChanged()
    /// A search source has a new answer for the query on screen (one calculated off the main thread):
    /// Search asks the sources again, keeping the selected result where it still exists.
    func searchResultsChanged()
}

extension ModuleShell {
    func tabVisible(_ id: String) -> Bool { false }
    func updatePeek(_ handle: PeekHandle, leading: String, trailing: String) {}
    @discardableResult
    func peek(symbol: String, tint: NSColor, leading: String, trailing: String, gauge: PeekGauge?, seconds: TimeInterval?) -> PeekHandle? {
        peek(symbol: symbol, tint: tint, leading: leading, trailing: trailing, seconds: seconds)
    }
    func updatePeek(_ handle: PeekHandle, leading: String, trailing: String, gauge: PeekGauge?) {
        updatePeek(handle, leading: leading, trailing: trailing)
    }
    var gameActive: Bool { false }
}

struct ModuleContext {
    let settings: SettingsStore
    let registries: ModuleRegistries
    weak var shell: ModuleShell?
    /// Every sound a module plays: add it in `initialize`, then `play(id)`.
    let sounds: SoundRegistry
    /// Every lasting global hotkey a module owns.
    let shortcuts: ShortcutRegistry
    /// Shared microphone and camera watcher; observe it, and remove yourself in `stop`.
    let capture: CaptureWatch

    init(settings: SettingsStore, registries: ModuleRegistries, shell: ModuleShell?,
         sounds: SoundRegistry? = nil, shortcuts: ShortcutRegistry? = nil, capture: CaptureWatch? = nil) {
        self.settings = settings
        self.registries = registries
        self.shell = shell
        self.sounds = sounds ?? SoundRegistry(store: settings)
        self.shortcuts = shortcuts ?? ShortcutRegistry(store: settings)
        self.capture = capture ?? CaptureWatch()
    }
}

protocol NotchModule: AnyObject {
    func initialize(_ context: ModuleContext)
    /// `panel` is true only while an owned Home card or tab is on screen. Presentation changes
    /// update this without stopping the module; collapsed status has its own visibility rules.
    func setVisibility(panel: Bool, activeTab: String)
    func systemDidWake()
    func stop()
}

/// A control with a browser-style middle-click action (a sheet tab closes). The debug channel's
/// `press --button middle` runs it as a press and a release, inside or away from the control.
protocol MiddleClickTarget: NSView { func middleClick(releasedInside: Bool) }

/// Tab content that restores its own input focus when explicitly opened with the keyboard.
protocol PanelKeyboardContent: AnyObject { func focusKeyboard() }
