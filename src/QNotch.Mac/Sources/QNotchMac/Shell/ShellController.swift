import AppKit
import QNotchMacCore

final class ShellController: NSObject, ModuleShell, NSWindowDelegate {
    private let notch = NotchSurface()
    var panel: NotchPanel { notch.panel }
    var surface: NotchSurfaceView { notch.view }
    /// A picture theme's part stands inside a card and is watched (for checks).
    var watchesPartInside: Bool { notch.watchesInside }
    let store: SettingsStore
    let registries = ModuleRegistries()
    let sounds: SoundRegistry
    let shortcuts: ShortcutRegistry
    let capture = CaptureWatch()
    private(set) var gameMode: GameModeController!
    var gameActive: Bool { gameMode?.active == true }
    private(set) var general: GeneralSettings
    private(set) var state = ShellState()
    private(set) var activeTab = "home"
    private var loaded: [(id: String, module: NotchModule)] = []
    var modules: [NotchModule] { loaded.map(\.module) }
    private(set) var displayMessage = ""
    private(set) var surfaceRevision = 0
    /// Width of each status wing beside the camera, or the floating pill's content width.
    var wing: CGFloat { notch.wing }
    /// Opt-in native smoke trace; nil in normal operation, with no scheduled work of its own.
    var hoverTrace: ((String) -> Void)?
    private func traceHover(_ event: String) {
        guard let hoverTrace else { return }
        let point = NSEvent.mouseLocation
        hoverTrace("t=\(ProcessInfo.processInfo.systemUptime) \(event) pointer=\(point) expected=\(String(describing: expectedFrame)) segment=\(segmentID(at: point) ?? "none") suppressed=\(hoverSuppressed) state=\(state.presentation) task_cancelled=\(String(describing: notch.dwellTask?.isCancelled))")
    }
    private var leaveTask: DispatchWorkItem?
    private var globalClick: Any?
    private var localClick: Any?
    private var globalMenuPointer: Any?
    private var localMenuPointer: Any?
    var menuBarRevealed: Bool { notch.menuBarRevealed }
    private var observers: [NSObjectProtocol] = []
    private var workspaceObservers: [NSObjectProtocol] = []
    private var lockObservers: [NSObjectProtocol] = []
    private var previousApp: NSRunningApplication?
    private var settingsController: SettingsController?
    private var settingsCloseObserver: NSObjectProtocol?
    /// The Settings page shown last, so Settings reopens where it was after its window was released.
    private var lastSettingsPage: String?
    private var contentCache: [String: NSView] = [:]
    /// Releases `contentCache` once the panel has stayed closed for `contentReleaseDelay`.
    private var contentRelease: DispatchWorkItem?
    private var transientDetail: (cardID: String, view: NSView)?
    private var emphasizedCardID: String?
    private var panelView: PanelView?
    private var closingPanel: PanelView?
    private var searchView: SearchView?
    var status: StatusStrip { notch.status }
    private var screen: NSScreen?
    private var screensAsleep = false
    private var sessionInactive = false
    private var screenLocked = false
    var allowsPoolMotion: Bool { !screensAsleep && !screenLocked && !sessionInactive && !gameActive }
    /// The display the panel opens on. Not saved.
    private(set) var activeID: UInt32?
    /// The collapsed notch on every other display, by display id, while All displays is on.
    private(set) var satellites: [UInt32: Satellite] = [:]
    /// Displays that went missing and may still come back, by display id.
    private var lost: [UInt32: DispatchWorkItem] = [:]
    /// The active display's last layout, for while it is missing.
    private var lastLayout: DisplayLayout?
    /// Native diagnostics can exercise an external display without requiring that hardware.
    private var diagnosticLayout: DisplayLayout?
    var statusChanged: (() -> Void)?
    /// Sparkle updates; nil in development, diagnostic and isolated runs.
    var updater: Updater?
    /// A fresh install: no module is constructed until the welcome tour ends, so its feature
    /// choices apply directly.
    private(set) var modulesDeferred: Bool
    private(set) var onboarding: OnboardingController?
    /// `--snapshot`: the notch is drawn for the PNGs only. Its window stays transparent and lets the
    /// pointer through, and outside clicks do not close it.
    var renderOnly = false {
        didSet { updatePanelAccess() }
    }

    init(store: SettingsStore, deferModules: Bool = false, renderOnly: Bool = false) {
        self.renderOnly = renderOnly
        // A real panel can launch while loginwindow already covers this session.
        screenLocked = !renderOnly && (CGSessionCopyCurrentDictionary() as? [String: Any])?["CGSSessionScreenIsLocked"] as? Bool == true
        self.store = store
        modulesDeferred = deferModules
        general = store.load("general", default: GeneralSettings())
        Motion.userReduced = general.reduceMotion
        Palette.accentOverride = general.accent.flatMap(Palette.hex)
        // A diagnostic run starts with Default whatever is saved, so its pictures and numbers stay comparable. It never
        // reads the Custom file or the collection, so an imported name is in no picture, outline or report that is shared.
        if Runtime.diagnostics {
            general.style = NotchTheme.defaultStyle
        } else {
            customTheme = try? NotchTheme(contentsOf: store.directory.appendingPathComponent(NotchTheme.customFileName))
            // The collection is read when one of its themes shows or Settings shows the tiles (spec/picture-themes.md).
        }
        NotchPanel.hiddenFromCapture = general.hideFromCapture
        sounds = SoundRegistry(store: store)
        shortcuts = ShortcutRegistry(store: store)
        super.init()
        Palette.liquid = liquidLook()
        Palette.style = theme(general.style)
        surface.parts.states = pillStates
        surface.parts.covers = registries.covers
        pillStates.follow(Palette.pictures != nil)
        panel.alphaValue = renderOnly ? 0 : 1
        panel.ignoresMouseEvents = renderOnly
        panel.delegate = self
        panel.setAccessibilityLabel(L.t("shell.qnotch-panel"))
        surface.entered = { [weak self] in self?.pointerEntered() }
        notch.panelEdges = { [weak self] in self?.panelEdges() }
        surface.moved = { [weak self] in self?.updatePartsPassThrough(at: NSEvent.mouseLocation) }
        surface.liquidToneChanged = { [weak self] _ in self?.liquidToneChanged() }
        surface.exited = { [weak self] in self?.pointerLeft() }
        surface.fileDragEntered = { [weak self] files, point in self?.fileDragEntered(files, at: point, requireNotch: true) ?? [] }
        surface.fileDragUpdated = { [weak self] point in self?.fileDragUpdated(at: point) ?? [] }
        surface.fileDragExited = { [weak self] in self?.fileDragExited() }
        surface.filesDropped = { [weak self] files, point in self?.filesDropped(files, at: point) ?? false }
        surface.fileDragEnded = { [weak self] in self?.endDropScreen() }
        updateSurfaceLabel()
        surface.identifier = NSUserInterfaceItemIdentifier("pill")
        panel.clicked = { [weak self] point in
            guard let self else { return false }
            // A plain press on the open panel's empty header is only a drag handle: it does nothing.
            if self.state.expanded, self.panel.canNudge?(point) == true { return true }
            let opening = !self.state.expanded
            let target = opening ? self.segmentID(at: NSEvent.mouseLocation) : nil
            if !self.state.acceptsKeyboard { self.open(keyboard: true, on: self.activeID) }
            if let target { self.routeSegment(target) }
            return opening
        }
        panel.escaped = { [weak self] in Motion.fromKeyboard { self?.closePanel() } }
        panel.canNudge = { [weak self] point in
            guard let self, let layout = self.layout, !layout.integratesCameraHousing, !self.gameActive else { return false }
            return !self.state.expanded || self.onHeaderHandle(point)
        }
        panel.nudgeBegan = { [weak self] in self?.beginNudge() }
        panel.nudged = { [weak self] dx in self?.nudge(by: dx) }
        panel.nudgeEnded = { [weak self] doubleClick, velocity in self?.endNudge(center: doubleClick, velocity: velocity) }
        panel.typed = { [weak self] text in self?.typeToSearch(text) }
        panel.scrolled = { [weak self] event in
            guard let self else { return false }
            guard self.state.expanded else { self.scrolling.ignore(event); return false }
            return self.scrolling.handle(event, in: self.panel)
        }
        scrolling.covers = { [weak self] point in self?.panelCovers(point) ?? false }
        scrolling.busy = { [weak self] in self?.ignoresSwipes ?? true }
        scrolling.swiped = { [weak self] step in self?.swipeTab(step) }
        registerShellSearch()
        shortcuts.add("toggle", title: L.t("shell.toggle-panel"), hint: L.t("shell.opens-or-closes-the-panel-and"), gesture: "ctrl+opt+n", order: 0) { [weak self] in
            self?.toggleFromKeyboard()
        }
        shortcuts.add("gamemode", title: L.t("shell.cycle-game-mode"), hint: L.t("shell.auto-force-on-force-off"), gesture: "ctrl+opt+g", order: 10) { [weak self] in
            self?.gameMode.cycle()
        }
        gameMode = GameModeController(store: store)
        gameMode.displays = { [weak self] in
            guard let self, let screen = self.screen else { return [:] }
            // With one display chosen, which one it is makes no difference to the detection.
            guard self.general.allDisplays else { return [0: CGDisplayBounds(Self.displayID(screen))] }
            return Dictionary(NSScreen.screens.map { (Self.displayID($0), CGDisplayBounds(Self.displayID($0))) }) { first, _ in first }
        }
        gameMode.changed = { [weak self] in self?.applyGameMode() }
        shortcuts.changed = { [weak self] in self?.settingsController?.refreshShortcuts() }
        composeModules()
        store.problemChanged = { [weak self] in
            self?.settingsController?.refreshIssue()
            self?.statusChanged?()
        }
        resolveDisplay()
        rebuildSurface()
        globalClick = NSEvent.addGlobalMonitorForEvents(matching: [.leftMouseDown, .rightMouseDown]) { [weak self] _ in
            guard let self, !self.panel.frame.containsPointer(NSEvent.mouseLocation) else { return }
            self.clickedOutside()
        }
        localClick = NSEvent.addLocalMonitorForEvents(matching: [.leftMouseDown, .rightMouseDown]) { [weak self] event in
            guard let self else { return event }
            // A press on a satellite moves the panel; it never closes it first.
            if event.window !== self.panel, !self.satellites.values.contains(where: { $0.panel === event.window }) { self.clickedOutside() }
            return event
        }
        // Event-driven: no polling while the pointer is stationary. Entering the menu bar
        // outside QNotch yields its whole band, including icons underneath our wings.
        let pointerEvents: NSEvent.EventTypeMask = [.mouseMoved, .leftMouseDown, .leftMouseDragged, .leftMouseUp]
        globalMenuPointer = NSEvent.addGlobalMonitorForEvents(matching: pointerEvents) { [weak self] event in
            self?.pointerEvent(event.type)
        }
        localMenuPointer = NSEvent.addLocalMonitorForEvents(matching: pointerEvents) { [weak self] event in
            self?.pointerEvent(event.type)
            return event
        }
        let center = NotificationCenter.default
        observers.append(center.addObserver(forName: NSApplication.didChangeScreenParametersNotification, object: nil, queue: .main) { [weak self] _ in
            self?.displaysChanged()
        })
        observers.append(center.addObserver(forName: NSColor.systemColorsDidChangeNotification, object: nil, queue: .main) { [weak self] _ in
            self?.accentChanged()
        })
        observers.append(center.addObserver(forName: .NSProcessInfoPowerStateDidChange, object: nil, queue: .main) { [weak self] _ in
            guard let self else { return }
            for surface in [self.surface] + self.satellites.values.map(\.surface) {
                surface.gradient?.pool?.lowPower = ProcessInfo.processInfo.isLowPowerModeEnabled
            }
        })
        let workspace = NSWorkspace.shared.notificationCenter
        let distributed = DistributedNotificationCenter.default()
        let locked = Notification.Name("com.apple.screenIsLocked")
        for name in [locked, Notification.Name("com.apple.screenIsUnlocked")] {
            lockObservers.append(distributed.addObserver(forName: name, object: nil, queue: .main) { [weak self] note in
                self?.screenLocked = note.name == locked
                self?.updatePictureVisibility()
            })
        }
        for name in [NSWorkspace.screensDidSleepNotification, NSWorkspace.screensDidWakeNotification] {
            workspaceObservers.append(workspace.addObserver(forName: name, object: nil, queue: .main) { [weak self] note in
                self?.screensAsleep = note.name == NSWorkspace.screensDidSleepNotification
                self?.updatePictureVisibility()
            })
        }
        observers.append(center.addObserver(forName: NSWindow.didChangeOcclusionStateNotification, object: nil, queue: .main) { [weak self] note in
            guard let self, let panel = note.object as? NotchPanel, panel !== self.panel else { return }
            self.satellites.values.first { $0.panel === panel }?.updatePoolVisibility()
        })
        workspaceObservers.append(workspace.addObserver(forName: NSWorkspace.accessibilityDisplayOptionsDidChangeNotification, object: nil, queue: .main) { [weak self] _ in
            self?.displayOptionsChanged()
        })
        workspaceObservers.append(workspace.addObserver(forName: NSWorkspace.didWakeNotification, object: nil, queue: .main) { [weak self] _ in
            self?.systemDidWake()
        })
        workspaceObservers.append(workspace.addObserver(forName: NSWorkspace.willSleepNotification, object: nil, queue: .main) { [weak self] _ in
            self?.close(restoreFocus: false)
        })
        for name in [NSWorkspace.sessionDidResignActiveNotification, NSWorkspace.sessionDidBecomeActiveNotification] {
            workspaceObservers.append(workspace.addObserver(forName: name, object: nil, queue: .main) { [weak self] note in
                guard let self else { return }
                self.sessionInactive = note.name == NSWorkspace.sessionDidResignActiveNotification
                if self.sessionInactive { self.close(restoreFocus: false) }
                self.updatePictureVisibility()
            })
        }
        workspaceObservers.append(workspace.addObserver(forName: NSWorkspace.activeSpaceDidChangeNotification, object: nil, queue: .main) { [weak self] _ in
            guard let self else { return }
            // A display going missing also changes the Space; its hidden panel waits.
            if !self.activeLost { self.close(restoreFocus: false) }
            self.resolveDisplay(); self.rebuildSurface()
        })
        observers.append(center.addObserver(forName: .NSSystemTimeZoneDidChange, object: nil, queue: .main) { [weak self] _ in
            self?.pillStates.refresh()
        })
        observers.append(center.addObserver(forName: Notification.Name("NSSystemClockDidChangeNotification"), object: nil, queue: .main) { [weak self] _ in
            self?.systemDidWake()
        })
    }

    func start() {
        // One qnotch_active per launch once the modules run (after the first-run tour, if any); the day event reads them and the style live.
        if !modulesDeferred {
            Analytics.launched(directory: store.directory, modules: { [weak self] in
                guard let self else { return [] }
                return ModuleList.all.map(\.id).filter { self.general.isEnabled($0) }
            }, style: { [weak self] in self?.style ?? NotchTheme.defaultStyle })
        }
        guard screen != nil else { return }
        panel.orderFrontRegardless()
        if general.pinned { DispatchQueue.main.async { [weak self] in self?.open(keyboard: false, recordAction: false, on: self?.activeID) } }
    }

    /// A pinned panel stays open; it only gives the keyboard back.
    private func clickedOutside() {
        guard holds == 0, !renderOnly else { return }
        if general.pinned { releaseKeyboard() } else { close(restoreFocus: false) }
    }

    private func releaseKeyboard() {
        guard state.acceptsKeyboard else { return }
        state.releaseKeyboard()
        panel.keyboardAllowed = false
        panel.resignKey()
    }

    func togglePin() { Analytics.record("shell", "toggle_pin");
        updateGeneral { $0.pinned.toggle() }
        panelView?.setPinned(general.pinned)
        if !general.pinned, state.presentation == .hover, !panel.frame.containsPointer(NSEvent.mouseLocation) { pointerLeft() }
    }

    func actionsChanged() { statusChanged?() }

    func stop() {
        pillStates.follow(false)
        surface.showsPoolMotion = false
        surface.parts.show(nil)
        notch.cancelDwell(); leaveTask?.cancel()
        lost.values.forEach { $0.cancel() }
        satellites.values.forEach { $0.remove() }
        satellites = [:]
        modules.forEach { $0.stop() }
        if let globalClick { NSEvent.removeMonitor(globalClick) }
        if let localClick { NSEvent.removeMonitor(localClick) }
        if let globalMenuPointer { NSEvent.removeMonitor(globalMenuPointer) }
        if let localMenuPointer { NSEvent.removeMonitor(localMenuPointer) }
        observers.forEach { NotificationCenter.default.removeObserver($0) }
        workspaceObservers.forEach { NSWorkspace.shared.notificationCenter.removeObserver($0) }
        lockObservers.forEach { DistributedNotificationCenter.default().removeObserver($0) }
        panel.orderOut(nil)
    }

    // MARK: Modules and settings

    /// Stops modules that were turned off and constructs those turned on. Modules that stay on
    /// keep running untouched (a running countdown survives turning Note off).
    private func composeModules() {
        let wanted = modulesDeferred ? [] : ModuleList.all.filter { general.isEnabled($0.id) }
        for (id, module) in loaded where !wanted.contains(where: { $0.id == id }) {
            module.stop()
            for (command, owner) in ModuleList.consumerModules where owner == id { registries.consumers.capture[command] = nil }
            registries.removeAll(owner: id)
            sounds.removeAll(owner: id)
            shortcuts.remove { $0.owner == id }
        }
        loaded = wanted.map { info in
            if let existing = loaded.first(where: { $0.id == info.id }) { return existing }
            let module = info.make()
            registries.owner = info.id; sounds.owner = info.id; shortcuts.owner = info.id
            module.initialize(ModuleContext(settings: store, registries: registries, shell: self, sounds: sounds, shortcuts: shortcuts, capture: capture))
            registries.owner = nil; sounds.owner = nil; shortcuts.owner = nil
            return (info.id, module)
        }
        // Card and tab views of removed modules go; kept modules keep their (cached) views.
        let live = Set(registries.cards.items.map { "card." + $0.id } + registries.tabs.items.map { "tab." + $0.id })
        contentCache = contentCache.filter { live.contains($0.key) }
        contentCache["tab.search"] = nil
        searchView = nil
        // The notch takes file drags only while some module offers a place for them.
        for view in [surface] + satellites.values.map(\.surface) { view.acceptFiles(!registries.dropSources.items.isEmpty) }
        if registries.dropSources.items.isEmpty { endDropScreen() }
        if !tabs.contains(where: { $0.id == activeTab }) {
            activeTab = "home"
            if state.acceptsKeyboard { panel.makeFirstResponder(nil) }
        }
        buildStatus()
        syncTabShortcuts()
    }

    /// One shortcut per registered tab, unless the tab's module declared its own under the tab's id.
    private func syncTabShortcuts() {
        let items = registries.tabs.items
        let bindable = tabStripIDs.compactMap { id in items.first { $0.id == id } }.filter { tab in
            guard let own = shortcuts.shortcut(tab.id) else { return true }
            return own.owner != registries.tabs.owner(of: tab.id)
        }
        shortcuts.syncTabs(bindable.map { ($0.id, $0.title, general.isTabVisible($0.id)) }) { [weak self] in self?.summonTab($0) }
    }

    func updateGeneral(_ change: (inout GeneralSettings) -> Void) {
        let previous = general
        let disabled = general.disabledModules
        change(&general)
        Analytics.consent(general.shareUsageData)
        // Materialize the full order before anything disappears, including never-dragged defaults.
        // Later drags replace only shown slots, so hidden/off contributions keep their place.
        if previous.hiddenCards != general.hiddenCards || previous.disabledModules != general.disabledModules {
            general.cardOrder = LayoutOrder.remember(saved: general.cardOrder, defaults: registries.cards.items.map(\.id))
        }
        if previous.hiddenTabs != general.hiddenTabs || previous.disabledModules != general.disabledModules {
            general.tabOrder = LayoutOrder.remember(saved: general.tabOrder, defaults: registries.tabs.items.filter { $0.id != "search" }.map(\.id))
        }
        if previous.disabledModules != general.disabledModules || previous.hiddenCards != general.hiddenCards || previous.hiddenTabs != general.hiddenTabs {
            clearSegmentDetail()
        }
        store.save("general", general)
        if previous.hiddenNotchModules != general.hiddenNotchModules { pillStates.refresh() }
        if previous.openOnClick != general.openOnClick {
            notch.cancelDwell()
            updateSurfaceLabel()
        }
        if previous.cardSizes != general.cardSizes { homeView?.applySizes(general.cardSizes) }
        Motion.userReduced = general.reduceMotion
        if previous.reduceMotion != general.reduceMotion {
            for surface in [self.surface] + satellites.values.map(\.surface) {
                surface.refreshLight()
                surface.gradient?.pool?.refreshMotion()
                surface.parts.draw()
            }
        }
        Palette.accentOverride = general.accent.flatMap(Palette.hex)
        NotchPanel.hiddenFromCapture = general.hideFromCapture
        let theme = self.theme(general.style), liquid = liquidLook()
        if theme != Palette.style || liquid != Palette.liquid {
            showStyle(theme, liquid: liquid)
        } else if previous.accent != general.accent || previous.profileName != general.profileName {
            accentChanged()
        }
        if disabled != general.disabledModules || previous.enabledOptionalModules != general.enabledOptionalModules {
            composeModules()
            contentCache["home"] = nil
            discardPanel()
        } else if previous.hiddenCards != general.hiddenCards || previous.hiddenTabs != general.hiddenTabs {
            if previous.hiddenCards != general.hiddenCards {
                contentCache["home"] = nil
                if activeTab == "home", state.acceptsKeyboard { panel.makeFirstResponder(nil) }
            }
            if !general.isTabVisible(activeTab), previous.isTabVisible(activeTab) {
                activeTab = "home"
                if state.acceptsKeyboard { panel.makeFirstResponder(nil) }
            }
            discardPanel()
        }
        if previous.hiddenTabs != general.hiddenTabs || previous.tabOrder != general.tabOrder { syncTabShortcuts() }
        if previous.allDisplays != general.allDisplays { forgetLostDisplays(); gameMode.schedule() }
        resolveDisplay()
        rebuildSurface()
        updateVisibility()
        statusChanged?()
    }

    var surfaceLabel: String { general.openOnClick ? L.t("shell.qnotch-click-to-open-the-panel") : L.t("shell.qnotch-hover-or-click-to-open") }
    private func updateSurfaceLabel() { surface.setAccessibilityLabel(surfaceLabel) }

    /// Ends the first-run deferral: constructs the chosen modules and shows their status.
    func startModules() {
        guard modulesDeferred else { return }
        modulesDeferred = false
        composeModules()
        discardPanel()
        resolveDisplay()
        rebuildSurface()
        updateVisibility()
        statusChanged?()
        start()
    }

    /// A running module by id, nil when it is off (or not constructed yet).
    func module(_ id: String) -> NotchModule? { loaded.first { $0.id == id }?.module }

    // MARK: Welcome tour

    /// Opens the welcome tour, or brings it forward. `firstRun`: the fresh-install tour, before any
    /// module is constructed; the modules start when it ends.
    @discardableResult
    func showOnboarding(firstRun: Bool = false, isolated: Bool = false) -> OnboardingController {
        if let onboarding {
            onboarding.show()
            return onboarding
        }
        close(restoreFocus: false)
        // Recorded as pending, so a tour that never ends shows again at the next launch.
        if firstRun { updateGeneral { $0.onboardingDone = false } }
        let controller = OnboardingController(shell: self, firstRun: firstRun, isolated: isolated)
        controller.ended = { [weak self] in self?.onboardingEnded() }
        onboarding = controller
        controller.show()
        return controller
    }

    /// Finished, skipped or closed: never shown automatically again.
    private func onboardingEnded() {
        onboarding = nil
        if general.onboardingDone != true { updateGeneral { $0.onboardingDone = true } }
        startModules()
    }

    /// The tour's Open QNotch: the panel on Home, ready for typing.
    func openHome() {
        if activeTab != "home" { selectTab("home") }
        open(keyboard: true)
        // Opening during a notification peek moves to Notifications; Open QNotch means Home.
        if activeTab != "home" { selectTab("home") }
    }

    func closePanel() { Analytics.record("shell", "close_panel"); close() }
    func dismissPanel() { Analytics.record("shell", "close_panel"); close(restoreFocus: false) }

    private var lingerTask: DispatchWorkItem?

    // MARK: Holds and file drops

    private var holds = 0
    private final class Hold {
        weak var shell: ShellController?
        init(_ shell: ShellController) { self.shell = shell; shell.holds += 1 }
        deinit {
            guard let shell else { return }
            let release = {
                shell.holds -= 1
                // Released while the pointer is elsewhere: close after the usual leave delay.
                if shell.holds == 0 { DispatchQueue.main.async { if !shell.panel.frame.containsPointer(NSEvent.mouseLocation) { shell.pointerLeft() } } }
            }
            if Thread.isMainThread { release() } else { DispatchQueue.main.async(execute: release) }
        }
    }
    var isHeld: Bool { holds > 0 }
    func holdOpen() -> AnyObject { Hold(self) }

    // MARK: Drop screen

    /// The files of the drag over the notch, from entering until it ends or leaves.
    private(set) var dragFiles: [URL]?
    private(set) var dropScreen: DropScreenView? {
        didSet { updatePictureVisibility() }
    }
    private var dropHold: AnyObject?
    private var dropEnd: DispatchWorkItem?
    private var dropQueried = Date.distantPast
    /// Leaving the window or cancelling ends the screen after this, so the drag crossing an edge
    /// or the window resizing under it never flickers.
    static let dropEndDebounce: TimeInterval = 0.15

    /// A file drag entered the notch window (collapsed pill or open panel, including a drag that
    /// started inside the panel). A collapsed pill opens at once, with no hover dwell: a file held
    /// still against the top edge of the screen makes the Dock open Mission Control.
    /// `requireNotch`: a closing morph's padded window is not the notch, so it must not reopen.
    @discardableResult
    func fileDragEntered(_ files: [URL], at point: NSPoint, requireNotch: Bool = false, on display: UInt32? = nil) -> NSDragOperation {
        dropEnd?.cancel(); dropEnd = nil
        dropApproached = false
        guard !files.isEmpty, acceptsFileDrags else { return [] }
        leaveTask?.cancel()
        dragFiles = files
        if !state.expanded || (display != nil && display != activeID) {
            if requireNotch, !onCollapsedNotch(NSEvent.mouseLocation) { return [] }
            open(keyboard: false, recordAction: false, on: display ?? activeID)
            showDropScreen()
            // `point` predates the window's resize; the next drag update hit-tests the tiles.
            return []
        }
        showDropScreen()
        return dropScreen?.hover(at: point) ?? []
    }

    private var acceptsFileDrags: Bool { !gameActive && !modulesDeferred && screen != nil && !registries.dropSources.items.isEmpty }

    // MARK: Approaching file drags

    /// How far below (and beside) the collapsed notch a rising file drag opens the drop screen, so
    /// its tiles appear under the pointer before it reaches the top edge of the screen. Small, and
    /// only after steady upward travel, so a drag across a window's tab bar is left alone.
    static let dropApproachReach = CGSize(width: 16, height: 48)
    static let dropApproachRise: CGFloat = 8
    /// The drag pasteboard's change count once read, when a followed drag ended, or when the panel
    /// last closed outside one. The pasteboard keeps old drags' contents, so only a different
    /// count is a new drag, and each is read at most once.
    private var dragBoardHandled = NSPasteboard(name: .drag).changeCount
    /// The drop screen opened for a nearby drag that has not entered the window yet, so the
    /// window's drag events cannot end it.
    private var dropApproached = false
    /// The previous position of the press being dragged.
    private var lastDragPoint: NSPoint?
    /// Points of unbroken, mostly upward travel in the current drag.
    private var dragRise: CGFloat = 0

    /// Where a file drag opens the collapsed notch before touching it.
    private var dropApproachZone: CGRect? { layout.map { Self.dropApproachZone($0.surface(expanded: false, wing: wing)) } }
    private static func dropApproachZone(_ frame: CGRect) -> CGRect {
        let reach = Self.dropApproachReach
        return CGRect(x: frame.minX - reach.width, y: frame.minY - reach.height,
                      width: frame.width + reach.width * 2, height: frame.height + reach.height)
    }

    /// The display whose collapsed notch a rising file drag at `point` is close to.
    private func approachedDisplay(at point: NSPoint) -> UInt32? {
        if !state.expanded, !menuBarRevealed, dropApproachZone?.containsPointer(point) == true { return activeID }
        guard canMove else { return nil }
        return satellites.values.first { !$0.menuBarRevealed && Self.dropApproachZone($0.settledFrame).containsPointer(point) }?.displayID
    }

    private func pointerEvent(_ type: NSEvent.EventType) {
        updateMenuBarAccess(at: NSEvent.mouseLocation)
        updatePartsPassThrough(at: NSEvent.mouseLocation)
        // A plain move has no button down, so a drag still being tracked ended unseen.
        if type != .mouseMoved { trackFileDrag(type) } else if lastDragPoint != nil { trackFileDrag(.leftMouseUp) }
    }

    /// Every left-button press, drag and release, in any app. Only a new drag rising near the
    /// collapsed notch reads the drag pasteboard.
    private func trackFileDrag(_ type: NSEvent.EventType) {
        let point = NSEvent.mouseLocation
        switch type {
        case .leftMouseDown:
            // A new press means any earlier drag is over, even if its release went unseen.
            if lastDragPoint != nil { dragBoardHandled = NSPasteboard(name: .drag).changeCount }
            lastDragPoint = nil
            dragRise = 0
            if dropApproached || (dragFiles != nil && dropScreen == nil) { endDropScreen() }
        case .leftMouseDragged:
            if let last = lastDragPoint {
                let dy = point.y - last.y
                dragRise = dy > abs(point.x - last.x) ? dragRise + dy : 0
            }
            lastDragPoint = point
            if dropApproached {
                // Moved away without entering the window, which would take over the drag.
                if !panel.frame.containsPointer(point), dropApproachZone?.containsPointer(point) != true { endDropScreen() }
                return
            }
            guard dragRise >= Self.dropApproachRise, dragFiles == nil, !renderOnly, !general.openOnClick, acceptsFileDrags,
                  let display = approachedDisplay(at: point) else { return }
            let board = NSPasteboard(name: .drag)
            guard board.changeCount != dragBoardHandled else { return }
            dragBoardHandled = board.changeCount
            let files = (board.readObjects(forClasses: [NSURL.self], options: [.urlReadingFileURLsOnly: true]) as? [URL]) ?? []
            guard !files.isEmpty else { return }
            fileDragEntered(files, at: .zero, on: display)
            dropApproached = dropScreen != nil
        case .leftMouseUp:
            guard lastDragPoint != nil else { return }
            lastDragPoint = nil
            dragRise = 0
            dragBoardHandled = NSPasteboard(name: .drag).changeCount
            // Refused in a closing morph's padding: no screen to end, only the drag's files.
            if dragFiles != nil, dropScreen == nil { endDropScreen() }
            // A release the window takes ends the screen itself or clears `dropApproached`;
            // after the debounce, nothing else would end this one.
            guard dropApproached else { return }
            dropEnd?.cancel()
            let task = DispatchWorkItem { [weak self] in
                if self?.dropApproached == true { self?.endDropScreen() }
            }
            dropEnd = task
            DispatchQueue.main.asyncAfter(deadline: .now() + Self.dropEndDebounce, execute: task)
        default:
            break
        }
    }

    func fileDragUpdated(at point: NSPoint) -> NSDragOperation {
        guard dragFiles != nil else { return [] }
        dropEnd?.cancel(); dropEnd = nil
        // Refused in a closing morph's padding, then reached the notch or an opened panel.
        if dropScreen == nil, state.expanded || onCollapsedNotch(NSEvent.mouseLocation) {
            if !state.expanded { open(keyboard: false, recordAction: false, on: activeID) }
            showDropScreen()
        }
        guard let dropScreen else { return [] }
        // Sources may change under a resting drag (a device went offline); cheap, and the
        // screen rebuilds only when its model changed.
        if Date().timeIntervalSince(dropQueried) > 0.25 { refreshDropScreen() }
        return dropScreen.hover(at: point)
    }

    func fileDragExited() {
        dropScreen?.hover(at: nil)
        dropEnd?.cancel()
        let task = DispatchWorkItem { [weak self] in self?.endDropScreen() }
        dropEnd = task
        DispatchQueue.main.asyncAfter(deadline: .now() + Self.dropEndDebounce, execute: task)
    }

    /// Released over the notch: an enabled tile's target takes the files once the screen has
    /// closed. Anywhere else the drop is refused and nothing happens.
    func filesDropped(_ files: [URL], at point: NSPoint) -> Bool {
        guard let dropScreen, let tile = dropScreen.tile(at: point), let drop = dropScreen.action(for: tile) else {
            endDropScreen()
            return false
        }
        endDropScreen()
        drop(files)
        return true
    }

    /// Shows the drop screen over the open panel for `dragFiles`, holding the panel open.
    func showDropScreen() {
        guard dragFiles != nil, state.expanded else { return }
        if dropScreen == nil {
            let view = DropScreenView()
            view.pressed = { [weak self] tile in
                guard let self, let files = self.dragFiles, let drop = self.dropScreen?.action(for: tile) else { return }
                self.endDropScreen()
                drop(files)
            }
            dropScreen = view
            surface.quietsLight = true
            dropHold = holdOpen()
            setEditing(false)
            if state.acceptsKeyboard { panel.makeFirstResponder(nil) }
            Analytics.record("shell", "show_drop_screen")
        }
        refreshDropScreen()
        panelView?.setDropScreen(dropScreen)
        updateVisibility()
    }

    private func refreshDropScreen() {
        guard let files = dragFiles, let dropScreen else { return }
        dropQueried = Date()
        let made = DropScreenModel.make(files: files, sources: registries.dropSources.items)
        if dropScreen.apply(made.model, actions: made.actions) { dropScreen.layoutSubtreeIfNeeded() }
    }

    /// Ends the drag's screen: the panel shows its tabs again and the normal leave logic decides
    /// whether it stays open.
    func endDropScreen() {
        dropApproached = false
        dropEnd?.cancel(); dropEnd = nil
        let hadScreen = dropScreen != nil
        let hadDrag = dragFiles != nil
        dragFiles = nil
        guard hadScreen else {
            if hadDrag, !panel.frame.containsPointer(NSEvent.mouseLocation) { pointerLeft() }
            return
        }
        dropScreen?.hover(at: nil)
        dropScreen = nil
        surface.quietsLight = false
        (panelView ?? closingPanel)?.setDropScreen(nil)
        updateVisibility()
        // Released last: if the pointer is outside, the hold's release starts the leave delay.
        dropHold = nil
    }

    @discardableResult
    func tryOpenPanel(tab: String, linger: TimeInterval) -> Bool {
        let previousSuppression = Analytics.suppressed; Analytics.suppressed = true
        defer { Analytics.suppressed = previousSuppression }
        guard screen != nil, !gameActive else { return false }
        guard !state.expanded else { return true }
        selectTab(tab)
        open(keyboard: false)
        lingerTask?.cancel()
        let task = DispatchWorkItem { [weak self] in
            guard let self, self.state.presentation == .hover, !self.general.pinned,
                  !self.panel.frame.containsPointer(NSEvent.mouseLocation) else { return }
            self.close(restoreFocus: false)
        }
        lingerTask = task
        DispatchQueue.main.asyncAfter(deadline: .now() + max(linger, Double(general.closeDelayMs) / 1000), execute: task)
        return true
    }

    func openSettings() { openSettings(page: nil) }
    func openSettings(section: String) { openSettings(page: "module." + section) }

    func openSettings(page: String?) { Analytics.record("shell", "open_settings");
        close(restoreFocus: false)
        makeSettings().show(page: page)
    }

    var settings: SettingsController? { settingsController }

    // MARK: Display

    static func displayID(_ screen: NSScreen) -> UInt32 {
        (screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber)?.uint32Value ?? 0
    }

    private func resolveDisplay() {
        let displays = NSScreen.screens
        let selected = general.displayID.flatMap { wanted in displays.first { Self.displayID($0) == wanted } }
        trackLostDisplays()
        if activeLost {
            statusChanged?()
            return
        }
        let active = general.allDisplays && displays.count > 1 ? activeID.flatMap { wanted in displays.first { Self.displayID($0) == wanted } } : nil
        // The first NSScreen is the menu-bar display; NSScreen.main follows keyboard focus.
        screen = active ?? selected ?? displays.first
        activeID = screen.map(Self.displayID)
        displayMessage = screen == nil ? L.t("shell.no-display-available-the-panel-is") :
            general.displayID != nil && selected == nil && !general.allDisplays ? L.t("shell.selected-display-unavailable-using-the-main") : ""
        if let layout, layout.hasCameraHousing, !layout.integratesCameraHousing {
            displayMessage += (displayMessage.isEmpty ? "" : " ") + L.t("shell.camera-geometry-unavailable-using-a-pill")
        }
        if screen == nil {
            clearSegmentDetail()
            state.close()
        if registries.transfers.current?.progress == nil { registries.transfers.current = nil }
            panel.orderOut(nil)
            updatePictureVisibility()
            updateVisibility()
        }
        statusChanged?()
    }

    var layout: DisplayLayout? {
        guard let screen else { return nil }
        guard var layout = activeLost ? lastLayout : layout(for: screen) else { return nil }
        if let nudgeOffset {
            layout.offset = nudgeOffset
            layout.edgeStretch = 8
        }
        return layout
    }

    /// Development only: `QNOTCH_MAC_FLOATING_PILL=1` treats every camera housing as one of unknown shape, so a built-in display
    /// shows the floating pill below the menu bar, as a Mac without a housing map would.
    private static let floatingPill = ProcessInfo.processInfo.environment["QNOTCH_MAC_FLOATING_PILL"] == "1"

    func layout(for screen: NSScreen) -> DisplayLayout {
        let gap: CGRect?
        if !Self.floatingPill, let left = screen.auxiliaryTopLeftArea, let right = screen.auxiliaryTopRightArea {
            gap = CGRect(x: left.maxX, y: screen.frame.maxY - screen.safeAreaInsets.top,
                         width: max(0, right.minX - left.maxX), height: screen.safeAreaInsets.top)
        } else { gap = nil }
        var layout = diagnosticLayout ?? DisplayLayout(frame: screen.frame, visibleFrame: screen.visibleFrame, safeTop: screen.safeAreaInsets.top, cameraGap: gap)
        layout.offset = pillOffset(on: Self.displayID(screen))
        return layout
    }

    // MARK: All displays

    /// How long a display may be missing before it counts as disconnected: waking can list no
    /// displays, or only some, for a moment.
    static let lostGrace: TimeInterval = 2

    /// The active display is missing and may come back: its notch is hidden and the panel stays open.
    private var activeLost: Bool { activeID.map { lost[$0] != nil } ?? false }

    private func displaysChanged() {
        resolveDisplay(); rebuildSurface(); updateVisibility(); settingsController?.refreshDisplays()
        if general.allDisplays { applyGameMode() }
    }

    private func trackLostDisplays() {
        let present = Set(NSScreen.screens.map(Self.displayID))
        for id in Array(lost.keys) where present.contains(id) { lost.removeValue(forKey: id)?.cancel() }
        let known = Set(satellites.keys).union(activeID.map { [$0] } ?? [])
        guard general.allDisplays, known.count > 1 else { return }
        for id in known.subtracting(present) where lost[id] == nil {
            let task = DispatchWorkItem { [weak self] in self?.displayGone(id) }
            lost[id] = task
            DispatchQueue.main.asyncAfter(deadline: .now() + Self.lostGrace, execute: task)
        }
        if activeLost { updatePanelAccess() }
    }

    private func displayGone(_ id: UInt32) {
        if id == activeID { close() }
        lost[id] = nil
        satellites.removeValue(forKey: id)?.remove()
        // The main display takes over.
        if id == activeID { activeID = NSScreen.screens.first.map(Self.displayID) }
        displaysChanged()
    }

    private func forgetLostDisplays() {
        lost.values.forEach { $0.cancel() }
        lost = [:]
    }

    /// One satellite per display other than the active one, while All displays is on. Until per-display
    /// game mode (spec/all-displays.md, Delivery) a display a game covers shows nothing.
    private func syncSatellites() {
        let shown = general.allDisplays && !renderOnly && !gameActive && screen != nil
        let displays = shown ? NSScreen.screens.filter { screen in
            let id = Self.displayID(screen)
            return id != activeID && !gameMode.steppedAside.contains(id)
        } : []
        for (id, satellite) in satellites where !displays.contains(where: { Self.displayID($0) == id }) {
            if shown, lost[id] != nil {
                satellite.hide()
            } else {
                satellite.remove()
                satellites[id] = nil
            }
        }
        for screen in displays {
            let id = Self.displayID(screen)
            if let satellite = satellites[id] { satellite.update(layout: layout(for: screen)) } else { satellites[id] = Satellite(shell: self, displayID: id, layout: layout(for: screen)) }
        }
    }

    /// A hold (edit mode, a drag from the panel, a dialog, the drop screen) keeps an open panel where it is.
    var canMove: Bool { !state.expanded || holds == 0 }

    private var pointerDisplay: UInt32? {
        NSScreen.screens.first { NSMouseInRect(NSEvent.mouseLocation, $0.frame, false) }.map(Self.displayID)
    }

    /// Makes `id` the active display: the real window goes there and a satellite takes its place. One
    /// window always draws each display's notch: the leaving satellite is under the real window before
    /// that moves, and the arriving one stays under it until it has drawn.
    private func activate(_ id: UInt32) {
        guard id != activeID, canMove, let arriving = satellites[id], lost[id] == nil, let old = screen,
              let target = NSScreen.screens.first(where: { Self.displayID($0) == id }) else { return }
        notch.cancelDwell(); leaveTask?.cancel()
        if let closingPanel {
            closingPanel.removeFromSuperview()
            closingPanel.layer?.removeAllAnimations()
            self.closingPanel = nil
        }
        notch.hovering = false
        hoverSuppressed = false
        let shape = arriving.surface.visibleShapeBounds
        if let activeID, lost[activeID] == nil, !gameMode.steppedAside.contains(activeID) {
            satellites[activeID] = Satellite(shell: self, displayID: activeID, layout: layout(for: old), under: panel)
        }
        screen = target
        activeID = id
        satellites[id] = nil
        guard let layout else { return }
        CATransaction.flush()
        panel.alphaValue = 0
        configureSurface(layout)
        notch.take(shape, layout: layout, expanded: state.expanded, peeking: peekShown)
        panel.displayIfNeeded()
        CATransaction.flush()
        updatePanelAccess()
        arriving.retire()
        statusChanged?()
        guard state.expanded, let panelView else { return }
        present(.open)
        if notch.animates(.open) { Motion.enter(panelView, delay: 0.07, duration: 0.3, up: 10) }
    }

    /// The pointer rested on a satellite for the hover delay. An open panel follows only if the
    /// pointer leaving would close it.
    func satelliteDwelled(_ satellite: Satellite, at point: NSPoint) {
        guard !gameActive, !general.openOnClick, canMove,
              !state.expanded || (state.presentation == .hover && !general.pinned) else { return }
        let target = !state.expanded && general.hoverOpensSegment ? satellite.segmentID(at: point) : nil
        open(keyboard: false, on: satellite.displayID)
        if let target, state.expanded { routeSegment(target) }
    }

    /// A click, or a press by assistive technology, on a satellite or one of its segments. A panel
    /// that moves keeps its tab.
    func satellitePressed(_ satellite: Satellite, segment: String?) {
        guard !gameActive, canMove else { return }
        let opening = !state.expanded
        open(keyboard: true, on: satellite.displayID)
        if opening, let segment, state.expanded { routeSegment(segment) }
    }

    /// A file drag is over a satellite. The panel's window is about to cover it and take over the
    /// drag events; until then the pointer monitors end the screen.
    func satelliteDragged(_ satellite: Satellite, files: [URL]) {
        guard !files.isEmpty, acceptsFileDrags, canMove, satellites[satellite.displayID] === satellite else { return }
        fileDragEntered(files, at: .zero, on: satellite.displayID)
        dropApproached = dropScreen != nil
    }

    /// Render synthetic display geometry through the real shell, invisibly and with isolated
    /// diagnostic data. The selected physical display and its saved offsets are not changed.
    func withDiagnosticLayout(_ layout: DisplayLayout, perform: () throws -> Void) rethrows {
        let previous = diagnosticLayout
        let wasRenderOnly = renderOnly
        diagnosticLayout = layout
        renderOnly = true
        rebuildSurface()
        defer {
            diagnosticLayout = previous
            rebuildSurface()
            renderOnly = wasRenderOnly
        }
        try perform()
    }

    /// The settled window frame for the current presentation.
    var expectedFrame: CGRect? { layout.map { notch.rect($0, expanded: state.expanded) } }

    /// Whether `point` is on the collapsed notch as hovering draws it. Hover decisions use this,
    /// never the window: a morph pads the window with transparent room for its spring, and a
    /// pointer in that padding is not on the notch.
    private func onCollapsedNotch(_ point: NSPoint) -> Bool {
        guard let layout, !state.expanded else { return false }
        // A picture theme's part that hangs out belongs to the pill where it has visible pixels.
        return notch.rect(layout, expanded: false, swollen: true).containsPointer(point) || notch.onPart(point)
    }

    /// The window holds the parts that hang out of the pill: where they are transparent, the pointer and its clicks go to
    /// what is under them (spec/picture-themes.md, Parts).
    private var partsPassThrough = false

    private func updatePartsPassThrough(at point: NSPoint) {
        let through = !state.expanded && notch.inPartsReach(point) && !onCollapsedNotch(point)
        guard through != partsPassThrough else { return }
        partsPassThrough = through
        updatePanelAccess()
        // Back on the pill or a part from a place that let the pointer through: no entry event comes.
        if !through, onCollapsedNotch(point) { pointerEntered() } else if through { pointerLeft() }
    }

    /// Keep the menu bar in front while traversing it, even across QNotch's footprint.
    /// Approaching QNotch directly from below preserves its normal hover/click behavior.
    func updateMenuBarAccess(at point: CGPoint) {
        guard !renderOnly, !gameActive, let layout else { return }
        notch.updateMenuBarAccess(at: point, layout: layout, expanded: state.expanded)
        for satellite in satellites.values { satellite.updateMenuBarAccess(at: point) }
    }

    // MARK: Hover, open and close

    /// After an explicit close (Escape, Settings, Show, a pick) with the pointer still on the
    /// notch, hover stays off until the pointer leaves, so the panel does not spring back open.
    private var hoverSuppressed = false

    private func setHovering(_ value: Bool) {
        guard notch.hovering != value else { return }
        notch.hovering = value
        if !state.expanded, Motion.moves { present(.hover) }
    }

    func pointerEntered() {
        traceHover("entered")
        leaveTask?.cancel()
        guard !gameActive, !menuBarRevealed else { return }
        guard !state.expanded else { return }
        // Entering a morph's padded window is not entering the notch; `settle` catches a pointer
        // that moves on from there without leaving the window.
        guard onCollapsedNotch(NSEvent.mouseLocation) else { return }
        if hoverSuppressed {
            guard !onHoverTarget(NSEvent.mouseLocation) else { return }
            hoverSuppressed = false
        }
        setHovering(true)
        notch.cancelDwell()
        // Open on Click: the hover glow still shows the notch is under the pointer, but only a click opens it.
        guard !general.openOnClick else { return }
        // The settled shape, not the window: while a close morph runs, the window still covers
        // the panel's old area, and a pointer there must not reopen it.
        notch.dwell(milliseconds: general.hoverDelayMs) { [weak self] in
            self?.traceHover("dwell-fired")
            guard let self, !self.hoverSuppressed, self.onHoverTarget(NSEvent.mouseLocation) else { return }
            self.completeHover(at: NSEvent.mouseLocation)
        }
        traceHover("scheduled delay_ms=\(general.hoverDelayMs) deadline=\(ProcessInfo.processInfo.systemUptime + Double(general.hoverDelayMs) / 1000)")
    }

    /// The settled shape, or a visible pixel of a picture theme's part that hangs out of the collapsed pill.
    private func onHoverTarget(_ point: NSPoint) -> Bool {
        expectedFrame?.containsPointer(point) == true || (!state.expanded && notch.onPart(point))
    }

    /// Resolve at the dwell deadline, in screen coordinates, before expansion changes the geometry.
    /// Already-expanded openings are latched: crossing another segment never navigates.
    func completeHover(at point: NSPoint) {
        traceHover("completeHover requested=\(point)")
        guard !state.expanded, !hoverSuppressed, !gameActive, !general.openOnClick, onHoverTarget(point) else { return }
        let target = general.hoverOpensSegment ? segmentID(at: point) : nil
        open(keyboard: false, on: activeID)
        if let target, state.expanded { routeSegment(target) }
    }

    /// Live AppKit conversions account for negative display origins, world offsets and spill wings.
    func segmentID(at point: NSPoint) -> String? {
        guard !peekShown, !gameActive else { return nil }
        return status.segmentID(at: panel.convertPoint(fromScreen: point))
    }

    /// Explicit clicks and accessibility/keyboard presses route regardless of the hover preference.
    func activateSegment(_ id: String) {
        guard !gameActive else { return }
        open(keyboard: true, on: activeID)
        if state.expanded { routeSegment(id) }
    }

    private func clearSegmentDetail() {
        if let id = emphasizedCardID { (contentCache["card." + id] as? SegmentDetailContent)?.emphasize(nil) }
        emphasizedCardID = nil
        transientDetail?.view.removeFromSuperview()
        transientDetail?.view.layer?.removeAllAnimations()
        transientDetail = nil
    }

    private func routeSegment(_ id: String) {
        guard let item = registries.segments.items.first(where: { $0.id == id }), let destination = item.destination else {
            selectTab("home")
            return
        }
        switch destination {
        case .tab(let tab):
            let available = general.isTabVisible(tab) && registries.tabs.items.contains { $0.id == tab }
            selectTab(available ? tab : "home")
        case .card(let id, let emphasis, let allowsHiddenDetail):
            selectTab("home")
            guard let card = registries.cards.items.first(where: { $0.id == id }) else { return }
            let visible = general.isCardVisible(id)
            guard visible || allowsHiddenDetail else { return }
            let content = visible ? cached("card." + id, card.makeView) : card.makeView()
            if let emphasis {
                guard let details = content as? SegmentDetailContent, details.emphasize(emphasis) else { return }
                if visible { emphasizedCardID = id }
            }
            if visible {
                homeView?.revealCard(id)
            } else {
                // A temporary surface, never a new tab or a change to the saved Home layout.
                let back = actionButton(L.t("shell.back-to-home")) { [weak self] in self?.selectTab("home") }
                back.identifier = NSUserInterfaceItemIdentifier("segment-detail-home")
                let header = row([line(L.t("shell.card-details", card.title), size: 15, weight: .semibold, color: Palette.textPrimary), spacer(), back], spacing: 8)
                let host = NSView()
                let stack = column([header, content, spacer()], spacing: 18)
                embed(stack, in: host, inset: 12, fill: true)
                for view in [header, content] { view.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true }
                host.identifier = NSUserInterfaceItemIdentifier("segment-detail-" + id)
                transientDetail = (id, host)
                showBody()
                updateVisibility()
            }
        }
    }

    func pointerLeft() {
        traceHover("left; cancelling dwell")
        notch.cancelDwell()
        leaveTask?.cancel()
        // The window shrinks to the pill when a close settles, and AppKit's tracking area may then
        // report an exit and entry with the pointer never having left. Only a pointer outside the
        // settled pill ends the suppression after an explicit close.
        if !(hoverSuppressed && !state.expanded && onHoverTarget(NSEvent.mouseLocation)) {
            hoverSuppressed = false
        }
        if !onCollapsedNotch(NSEvent.mouseLocation) { setHovering(false) }
        guard state.presentation == .hover, !general.pinned, holds == 0 else { return }
        let task = DispatchWorkItem { [weak self] in
            guard let self, !self.general.pinned, self.holds == 0, !self.panel.frame.containsPointer(NSEvent.mouseLocation) else { return }
            self.clearSegmentDetail()
            self.state.pointerLeft()
            self.present(.close)
            self.updateVisibility()
        }
        leaveTask = task
        DispatchQueue.main.asyncAfter(deadline: .now() + .milliseconds(general.closeDelayMs), execute: task)
    }

    /// `display`: where the user asked for it; nil opens a closed panel on the display with the pointer.
    func open(keyboard: Bool, recordAction: Bool = true, on display: UInt32? = nil) {
        if recordAction { Analytics.record("shell", "open_panel") }
        // During the first-run tour there is nothing to show yet.
        guard screen != nil, !gameActive, !modulesDeferred else { return }
        notch.cancelDwell(); leaveTask?.cancel()
        if let display = display ?? (state.expanded ? nil : pointerDisplay) { activate(display) }
        // The menu bar's tone, in case macOS changed it without saying so: the panel opens in the glass it will wear.
        if !state.expanded { liquidTone?.refresh() }
        let wasExpanded = state.expanded
        notch.hovering = false
        if keyboard, !state.acceptsKeyboard { previousApp = NSWorkspace.shared.frontmostApplication }
        state.open(keyboard: keyboard)
        peekHandle?.end()
        panel.keyboardAllowed = state.acceptsKeyboard
        if !wasExpanded { present(.open) }
        updateVisibility()
        if keyboard {
            if !renderOnly { panel.makeKeyAndOrderFront(nil) }
            if activeTab == "search" { searchView?.focus(appending: "") }
            else if let input = contentCache["tab." + activeTab] as? PanelKeyboardContent { input.focusKeyboard() }
            else { panel.makeFirstResponder(nil) }
        } else { panel.orderFrontRegardless() }
    }

    func close(restoreFocus: Bool = true) {
        notch.cancelDwell(); leaveTask?.cancel()
        guard state.expanded else { return }
        endDropScreen()
        let restore = restoreFocus && panel.isKeyWindow
        hoverSuppressed = panel.frame.containsPointer(NSEvent.mouseLocation)
        notch.hovering = false
        setEditing(false)
        clearSegmentDetail()
        state.close()
        if registries.transfers.current?.progress == nil { registries.transfers.current = nil }
        panel.keyboardAllowed = false
        panel.resignKey()
        searchView?.clear()
        present(.close)
        updateVisibility()
        if restore, let previousApp, !previousApp.isTerminated,
           NSWorkspace.shared.frontmostApplication?.processIdentifier == ProcessInfo.processInfo.processIdentifier {
            previousApp.activate(options: [])
        }
        previousApp = nil
    }

    func windowDidResignKey(_ notification: Notification) {
        guard state.acceptsKeyboard, holds == 0 else { return }
        if general.pinned { releaseKeyboard() } else { close(restoreFocus: false) }
    }

    // MARK: Tabs and search

    private var tabs: [PanelView.Tab] {
        let visible = registries.tabs.items.filter { general.isTabVisible($0.id) || $0.id == activeTab }
        let search = visible.filter { $0.id == "search" }
        let items = visible.filter { $0.id != "search" }
        let order = LayoutOrder.apply(saved: general.tabOrder, defaults: items.map(\.id))
        return [PanelView.Tab(id: "home", symbol: "house", title: L.t("shell.home"))] +
            search.map { PanelView.Tab(id: $0.id, symbol: $0.symbol, title: $0.title) } +
            order.compactMap { id in items.first { $0.id == id } }.map { PanelView.Tab(id: $0.id, symbol: $0.symbol, title: $0.title) }
    }

    /// The tabs in the strip now, left to right: hidden ones only while selected.
    var shownTabIDs: [String] { tabs.map(\.id) }

    /// Every tab in strip order, hidden ones included.
    private var tabStripIDs: [String] {
        ["home"] + registries.tabs.items.filter { $0.id == "search" }.map(\.id) +
            LayoutOrder.apply(saved: general.tabOrder, defaults: registries.tabs.items.filter { $0.id != "search" }.map(\.id))
    }

    // MARK: Edit mode

    private(set) var editing = false
    private var editHold: AnyObject?
    private weak var homeView: HomeView?

    /// Jiggle and drag cards and tabs (Windows EditMode). The panel never auto-closes meanwhile.
    func toggleEditing() { Analytics.record("shell", "toggle_edit"); setEditing(!editing) }

    func setEditing(_ value: Bool) {
        guard editing != value else { return }
        editing = value
        editHold = value ? holdOpen() : nil
        homeView?.editing = value
        panelView?.setEditing(value, onHome: activeTab == "home")
        movePartsInPanel()
    }

    /// Where a picture theme's parts can stand in the open panel: Home's first row, while Home shows at its top and is not
    /// being edited, and what they must not cover (spec/picture-themes.md, In the panel).
    private func panelEdges() -> (cards: [CardView], header: [NSView])? {
        guard state.expanded, let panelView, panelView.dropScreen == nil, activeTab == "home", transientDetail == nil,
              let home = homeView, home.isDescendant(of: panelView) else { return nil }
        panelView.layoutSubtreeIfNeeded()
        return (home.firstRow, panelView.header)
    }

    /// Something in the open panel moved, came or went.
    private func movePartsInPanel() {
        guard state.expanded, let layout else { return }
        notch.moveParts(layout)
    }

    func tabVisible(_ id: String) -> Bool { general.isTabVisible(id) && registries.tabs.items.contains { $0.id == id } }

    func selectTab(_ id: String) { Analytics.record("shell", "select_tab", target: Analytics.canonical(id));
        let hadDetail = transientDetail != nil
        clearSegmentDetail()
        if hadDetail { showBody(); updateVisibility() }
        // Hidden tabs remain action/shortcut destinations. Show a temporary selected tab while
        // active, then remove it on leaving; Home and enabled Search retain their fixed positions.
        let ids = tabStripIDs
        guard let next = ids.firstIndex(of: id) else { return }
        let previous = ids.firstIndex(of: activeTab) ?? 0
        let stripChanges = !general.isTabVisible(activeTab) || !general.isTabVisible(id)
        guard id != activeTab else {
            if id == "search", state.acceptsKeyboard { searchView?.focus(appending: "") }
            else if state.acceptsKeyboard { (contentCache["tab." + id] as? PanelKeyboardContent)?.focusKeyboard() }
            return
        }
        if editing, id != "home" { setEditing(false) }
        activeTab = id
        if stripChanges {
            discardPanel()
            present(.none)
        }
        panelView?.select(id, animated: !Motion.instant)
        panelView?.setEditing(editing, onHome: id == "home")
        showBody(direction: next > previous ? 1 : -1, animated: !Motion.instant)
        movePartsInPanel()
        updateVisibility()
        if id == "search", state.acceptsKeyboard { searchView?.focus(appending: "") }
        else if state.acceptsKeyboard {
            if let input = contentCache["tab." + id] as? PanelKeyboardContent { input.focusKeyboard() }
            else { panel.makeFirstResponder(nil) }
        }
    }

    // MARK: Swipe between tabs

    let scrolling = PanelScrolling()

    /// Anywhere over the panel. A morph's padded window is not the panel.
    private func panelCovers(_ point: NSPoint) -> Bool { expectedFrame?.containsPointer(panel.convertPoint(toScreen: point)) == true }

    /// Under a sheet, such as the Calculator's Export, a click on a tab does nothing either.
    private var ignoresSwipes: Bool { editing || dropScreen != nil || gameActive || panel.attachedSheet != nil }

    /// The neighbouring tab, as a click on its button selects it; nothing past the first or last.
    private func swipeTab(_ step: TabSwipe.Step) {
        guard let next = TabSwipe.neighbour(of: activeTab, in: shownTabIDs, step) else { return }
        Analytics.withSurface("gesture") { selectTab(next) }
    }

    func searchResultsChanged() {
        guard activeTab == "search" else { return }
        searchView?.refreshResults()
    }

    private func typeToSearch(_ text: String) {
        guard searchAvailable, state.acceptsKeyboard else { return }
        selectTab("search")
        searchView?.focus(appending: text)
    }

    private var searchAvailable: Bool { !modulesDeferred && general.isEnabled("search") }

    /// Tabs (order 80) and Settings pages (order 90), as on Windows.
    private func registerShellSearch() {
        registries.searchSources.register(SearchSource(id: "tabs", order: 80) { [weak self] query in
            guard let self else { return [] }
            return self.tabs.filter { $0.id != "search" && $0.title.localizedCaseInsensitiveContains(query) }.map { tab in
                SearchHit(title: tab.title, detail: L.t("search.tab-opens-it"), symbol: tab.symbol) { [weak self] in self?.selectTab(tab.id) }
            }
        })
        registries.searchSources.register(SearchSource(id: "settings", order: 90) { [weak self] query in
            guard let self else { return [] }
            let pages = SettingsController.appPages.map { ($0.id, $0.title, $0.keywords) } +
                self.registries.settingsSections.items.map { ("module." + $0.id, $0.title, "") } +
                [("about", L.t("settings.about.title"), "version updates check for updates beta welcome tour onboarding")]
            return pages.filter { "\($0.1) \($0.2)".localizedCaseInsensitiveContains(query) }.map { page in
                SearchHit(title: page.1, detail: L.t("search.settings-opens-this-page"), symbol: "gearshape") { [weak self] in self?.openSettings(page: page.0) }
            }
        })
    }

    static let shellShortcuts: Set<String> = ["toggle", "gamemode"]

    // MARK: Game mode

    /// The notch steps aside: the panel cannot open, the surface ignores the mouse, peeks are off,
    /// and the wings show only the segments chosen for game mode, at the chosen opacity.
    private func applyGameMode() {
        pillStates.refresh()
        let active = gameActive
        if active { close(restoreFocus: false); peekHandle?.end() }
        updatePanelAccess()
        syncSatellites()
        leaveGame()
        for stack in status.clusters { stack.alphaValue = statusOpacity }
        applySegments()
        statusChanged?()
        settingsController?.refreshGameMode()
        NotificationCenter.default.post(name: .qnotchGameModeChanged, object: self)
    }

    /// A game covers the active display only: the panel closes and opens on another one from now on.
    private func leaveGame() {
        guard let activeID, gameMode.steppedAside.contains(activeID), !satellites.isEmpty else { return }
        close(restoreFocus: false)
        let free = NSScreen.screens.map(Self.displayID).filter { satellites[$0] != nil }
        if let next = pointerDisplay.flatMap({ free.contains($0) ? $0 : nil }) ?? free.first { activate(next) }
    }

    /// ⌃⌥N: opens the panel for typing, or closes it when it already has the keyboard.
    func toggleFromKeyboard() {
        if state.acceptsKeyboard { Analytics.record("shell", "close_panel"); close() } else { open(keyboard: true) }
    }

    /// ⌃⌥F: opens Search with the cursor in the box; pressed again there, it closes the panel.
    func summonSearch() {
        guard searchAvailable else { return }
        if state.acceptsKeyboard, activeTab == "search" { Analytics.record("shell", "close_panel"); close(); return }
        open(keyboard: true)
        selectTab("search")
        searchView?.focus(appending: "")
    }

    /// A tab's own hotkey: opens the panel on it with the keyboard or switches to it. Pressed while
    /// that tab is showing, it closes the panel.
    func summonTab(_ id: String) {
        guard !gameActive, !modulesDeferred, screen != nil, dropScreen == nil, general.isTabVisible(id),
              registries.tabs.items.contains(where: { $0.id == id }) else { return }
        if state.expanded, activeTab == id, transientDetail == nil { Analytics.record("shell", "close_panel"); close(); return }
        selectTab(id)
        open(keyboard: true)
        // Opening during a notification peek moves to Notifications; an explicit tab stays.
        if activeTab != id { selectTab(id) }
    }

    private func updateVisibility() {
        for (id, module) in loaded {
            // The drop screen covers every page; only the modules it lists are on screen.
            if dropScreen != nil {
                module.setVisibility(panel: state.expanded && !registries.dropSources.ids(owner: id).isEmpty, activeTab: activeTab)
                continue
            }
            let visible = transientDetail.map { registries.cards.owner(of: $0.cardID) == id } ?? (activeTab == "home"
                ? registries.cards.ids(owner: id).contains(where: general.isCardVisible)
                : registries.tabs.owner(of: activeTab) == id)
            module.setVisibility(panel: state.expanded && visible, activeTab: activeTab)
        }
    }

    private func showBody(direction: Int = 0, animated: Bool = false) {
        guard let panelView else { return }
        let content: NSView
        if let detail = transientDetail {
            panelView.show(detail.view, direction: direction, animated: animated)
            return
        }
        switch activeTab {
        case "home":
            content = cached("home") { [unowned self] in self.makeHome() }
        default:
            if let tab = registries.tabs.items.first(where: { $0.id == activeTab }) {
                content = cached("tab." + tab.id) {
                    let body = tab.makeView()
                    return tab.id == "search" ? body : TabPageView(id: tab.id, title: tab.title, content: body)
                }
                if tab.id == "search" { searchView = content as? SearchView }
            } else {
                content = placeholder(symbol: "exclamationmark.triangle", title: L.t("shell.unavailable"), detail: L.t("shell.this-module-is-not-available"))
            }
        }
        panelView.show(content, direction: direction, animated: animated)
    }

    private func makeHome() -> NSView {
        let cards = registries.cards.items.filter { general.isCardVisible($0.id) }
        guard !cards.isEmpty else {
            return placeholder(symbol: "square.grid.2x2", title: L.t("shell.your-home-is-empty"), detail: L.t("shell.choose-what-appears-here-in-settings"),
                               action: (L.t("shell.open-settings"), { [weak self] in self?.openSettings(page: "features") }))
        }
        let order = LayoutOrder.apply(saved: general.cardOrder, defaults: cards.map(\.id))
        let ordered = order.compactMap { id in cards.first { $0.id == id } }
        let home = HomeView(cards: ordered.map { ($0, cached("card." + $0.id, $0.makeView)) }, sizes: general.cardSizes)
        home.resized = { [weak self] id, size in Analytics.record("shell", "resize_card"); self?.updateGeneral { $0.cardSizes[id] = size.rawValue } }
        home.reordered = { [weak self] ids in Analytics.record("shell", "reorder_cards"); self?.updateGeneral { $0.cardOrder = LayoutOrder.reorder(ids, saved: $0.cardOrder) } }
        home.editing = editing
        home.atTopChanged = { [weak self] in self?.movePartsInPanel() }
        homeView = home
        return home
    }

    /// How long the panel stays closed before its Home, cards and tabs are released. Reopened
    /// sooner, it shows the same views; later, they are built again from the modules' state
    /// (every module keeps its data and saves edits within a second, and holds views weakly).
    static let contentReleaseDelay: TimeInterval = 60

    private func scheduleContentRelease() {
        contentRelease?.cancel()
        let task = DispatchWorkItem { [weak self] in
            self?.contentRelease = nil
            self?.releaseContent()
        }
        contentRelease = task
        DispatchQueue.main.asyncAfter(deadline: .now() + Self.contentReleaseDelay, execute: task)
    }

    private func releaseContent() {
        guard !state.expanded, !contentCache.isEmpty else { return }
        // Still closing, editing or showing a drop screen: try again once that has passed.
        guard panelView == nil, closingPanel == nil, transientDetail == nil, !editing, dropScreen == nil else { return scheduleContentRelease() }
        contentCache.removeAll()
        searchView = nil
    }

    private func cached(_ id: String, _ factory: () -> NSView) -> NSView {
        if let view = contentCache[id] { return view }
        let view = factory()
        contentCache[id] = view
        return view
    }

    // MARK: Status segments

    private var statusOpacity: CGFloat { gameActive ? CGFloat(gameMode.settings.opacity) / 100 : 1 }

    /// The state the pill is in, for a picture theme (spec/picture-themes.md, States).
    private(set) lazy var pillStates: PillStates = {
        let states = PillStates(registry: registries.states) { [weak self] in self?.hiddenSegmentOwners ?? [] }
        states.changed = { [weak self] in self?.pillStateChanged() }
        states.detailChanged = { [weak self, weak states] in
            guard let self, let states else { return }
            for surface in [self.surface] + self.satellites.values.map(\.surface) {
                surface.gradient?.pool?.set(states.level)
                if states.hour != nil || Palette.pictures?.parts.contains(where: { $0.media != nil }) == true {
                    surface.parts.draw()
                }
            }
        }
        states.began = { [weak self] began, song in self?.pillStateBegan(began: began, song: song) }
        return states
    }()

    private func pillStateChanged() {
        for strip in strips { strip.stateLine?.show(pillStates) }
        if strips.contains(where: { $0.stateLine != nil }) { segmentsChanged() }
    }

    private func pillStateBegan(began: Bool, song: Bool) {
        for surface in [self.surface] + satellites.values.map(\.surface) { surface.parts.set(state: pillStates.state, began: began, song: song) }
    }

    private func buildStatus() {
        status.build(registries.segments, opacity: statusOpacity) { [weak self] id in self?.activateSegment(id) }
        pillStates.refresh()
        status.stateLine?.show(pillStates)
        measureWing()
        for satellite in satellites.values { satellite.buildStatus() }
    }

    /// Module owners whose segments do not show beside the notch now.
    var hiddenSegmentOwners: Set<String> { Set(general.hiddenNotchModules).union(gameActive ? Set(gameMode.settings.hiddenModules) : []) }

    /// Whether the wing changed.
    @discardableResult
    private func measureWing() -> Bool {
        notch.measureWing(layout, hidden: hiddenSegmentOwners, peeking: peekShown, game: gameActive)
    }

    private func layoutStatus() {
        guard let layout else { return }
        notch.layoutStatus(layout, expanded: state.expanded, peeking: peekShown)
    }

    // MARK: Peek

    private var peekHandle: PeekHandle?
    private(set) var peekLine: PeekLine?
    var peekShown: Bool { peekHandle != nil && !state.expanded }
    private var strips: [StatusStrip] { [status] + satellites.values.map(\.status) }

    @discardableResult
    func peek(symbol name: String, tint: NSColor, leading: String, trailing: String, seconds: TimeInterval?) -> PeekHandle? {
        peek(symbol: name, tint: tint, leading: leading, trailing: trailing, gauge: nil, seconds: seconds)
    }

    func peek(symbol name: String, tint: NSColor, leading: String, trailing: String, gauge: PeekGauge?, seconds: TimeInterval?) -> PeekHandle? {
        guard screen != nil, !state.expanded, !gameActive else { return nil }
        peekHandle?.end()
        let handle = PeekHandle { [weak self] handle in
            guard let self, self.peekHandle === handle else { return }
            self.peekHandle = nil
            // The line fades out the way it came, then the wings take their status back.
            for views in self.strips.dropFirst().map({ [$0.peekLeft, $0.peekRight] }) {
                for view in views { Motion.leave(view, duration: 0.12) { view.removeFromSuperview() } }
            }
            let views = [self.status.peekLeft, self.status.peekRight]
            Motion.leave(views[1], duration: 0.12) { views[1].removeFromSuperview() }
            Motion.leave(views[0], duration: 0.12) { [weak self] in
                views[0].removeFromSuperview()
                guard let self, self.peekHandle == nil else { return }
                self.applySegments()
                for view in self.strips.flatMap({ [$0.leading, $0.trailing] }) where !view.isHidden { Motion.enter(view, duration: 0.2) }
            }
        }
        peekHandle = handle
        let line = PeekLine(symbol: name, tint: tint, leading: leading, trailing: gauge == nil ? trailing : "", gauge: gauge)
        peekLine = line
        for strip in strips { strip.buildPeek(line, gaugeFrom: 0) }
        applySegments()
        for view in strips.flatMap({ [$0.peekLeft, $0.peekRight] }) { Motion.enter(view, delay: 0.05, duration: 0.18) }
        if let seconds {
            DispatchQueue.main.asyncAfter(deadline: .now() + min(10, max(1, seconds))) { [weak handle] in handle?.end() }
        }
        return handle
    }

    func updatePeek(_ handle: PeekHandle, leading: String, trailing: String) {
        updatePeek(handle, leading: leading, trailing: trailing, gauge: nil)
    }

    func updatePeek(_ handle: PeekHandle, leading: String, trailing: String, gauge: PeekGauge?) {
        let trailing = gauge == nil ? trailing : ""
        guard peekHandle === handle, !handle.ended, let line = peekLine,
              line.leading != leading || line.trailing != trailing || line.gauge != gauge else { return }
        let next = PeekLine(symbol: line.symbol, tint: line.tint, leading: leading, trailing: trailing, gauge: gauge)
        peekLine = next
        // A ring that stays moves from its old level; a new one sweeps in.
        for strip in strips { strip.buildPeek(next, gaugeFrom: line.gauge?.level ?? 0) }
        applySegments()
    }

    private var segmentsPending = false

    /// Modules' changes in one main-queue turn are measured once: launch has a burst of them, and
    /// each measure builds layout engines. The queued block runs before that turn's display commit.
    func segmentsChanged() {
        guard !segmentsPending else { return }
        segmentsPending = true
        DispatchQueue.main.async { [weak self] in
            guard let self, self.segmentsPending else { return }
            self.applySegments()
        }
    }

    /// Measures and places the status now.
    func applySegments() {
        segmentsPending = false
        for satellite in satellites.values { satellite.segmentsChanged() }
        let appearing = wing == 0
        guard measureWing() else { layoutStatus(); return }
        if state.expanded { layoutStatus() } else { present(.status) }
        if appearing, !state.expanded {
            for view in status.clusters { Motion.enter(view, delay: 0.08, duration: 0.28) }
        }
    }

    // MARK: Nudge (no physical camera housing)

    private var nudgeStart: CGFloat?
    /// Where the dragged pill shows, rubber-banded at the edges; nil when not dragging.
    private var nudgeOffset: CGFloat?
    /// A drag that began on the open panel: the panel is still folding into the carried notch.
    private var nudgeFolding = false
    /// Keep panel open was on when a drag folded the panel: it opens again once the notch lands.
    private(set) var reopensAfterNudge = false

    /// The open panel's empty header (window coordinates): the strip above the tab content, between
    /// and around its controls. Tabs, buttons, active status segments and a tab strip in edit mode
    /// keep their own presses.
    func onHeaderHandle(_ point: NSPoint) -> Bool {
        guard state.expanded, let panelView, panelView.dropScreen == nil, let content = panel.contentView,
              expectedFrame?.containsPointer(panel.convertPoint(toScreen: point)) == true,
              panelView.convert(point, from: nil).y > panelView.contentTop else { return false }
        var view = content.hitTest(content.superview?.convert(point, from: nil) ?? point)
        guard view != nil else { return false }
        while let current = view, current !== content.superview {
            switch current {
            case let slot as SegmentSlotView where slot.activate != nil: return false
            case is SegmentSlotView: break
            case let field as NSTextField where field.isEditable || field.isSelectable: return false
            case is NSTextField: break
            case let image as NSImageView where image.isEditable: return false
            case is NSImageView: break
            case is NSControl: return false
            case let bar as TabBar where bar.editing: return false
            default: break
            }
            view = current.superview
        }
        return true
    }

    /// The panel folds back into the notch being carried (Windows NotchNudge).
    private func beginNudge() {
        guard state.expanded else { return }
        let reopen = general.pinned
        nudgeFolding = true
        close()
        // Set after closing: an instant close settles at once, before the notch has moved.
        reopensAfterNudge = reopen
    }

    private func nudge(by dx: CGFloat) {
        guard let activeID, let layout else { return }
        if nudgeStart == nil { nudgeStart = pillOffset(on: activeID) }
        nudgeOffset = layout.dragged(offset: (nudgeStart ?? 0) + dx, width: layout.surface(expanded: false, wing: wing).width)
        // While the panel folds, the shape chases the pointer on a short spring; once it has caught
        // up it follows 1:1, as a drag of the collapsed notch does.
        if nudgeFolding, let target = expectedFrame {
            let shown = surface.visibleShapeBounds
            nudgeFolding = max(abs(shown.minX - target.minX), abs(shown.maxX - target.maxX),
                               abs(shown.minY - target.minY), abs(shown.maxY - target.maxY)) > 1
        }
        present(nudgeFolding ? .hover : .none)
    }

    /// Settles the pill at the center or an edge when it would coast close to one, and remembers
    /// the spot per display. A flick throws it and the spring carries on at the pointer's `velocity`.
    private func endNudge(center: Bool, velocity: CGFloat) { Analytics.withSurface("ui") { Analytics.record("shell", "move_notch") }
        guard let activeID, let layout else { return }
        let width = layout.surface(expanded: false, wing: wing).width
        let current = layout.offset
        let target = center ? 0 : layout.snapped(offset: current, width: width, velocity: velocity)
        let panelFrame = panelView?.frame
        nudgeStart = nil
        nudgeOffset = nil
        nudgeFolding = false
        setPillOffset(target, on: activeID)
        // A double-click on the open panel's header: the panel glides along with its notch.
        if let panelView, let panelFrame, let moved = self.layout {
            surface.place(panelView, at: moved.panelBody)
            Motion.settle(panelView, from: CGPoint(x: panelFrame.minX - panelView.frame.minX, y: 0))
        }
        // Lands, then opens again once settled when Keep panel open is on (`settle`).
        present(.release, velocity: center ? 0 : Fluid.relativeVelocity(velocity, from: current, to: target))
    }

    private func pillOffset(on display: UInt32) -> CGFloat { CGFloat(general.pillOffsets[String(display)] ?? 0) }

    /// Saved without `updateGeneral`: its surface rebuild would jump the notch to its spot before
    /// the release spring starts from where it shows.
    func setPillOffset(_ offset: CGFloat, on display: UInt32) {
        general.pillOffsets[String(display)] = offset == 0 ? nil : Double(offset)
        store.save("general", general)
    }

    // MARK: Profile

    var profileImageURL: URL { store.directory.appendingPathComponent("profile.png") }
    private var profileImage: NSImage?
    private var profileImageLoaded = false

    var profile: (name: String, image: NSImage?) {
        if !profileImageLoaded {
            profileImageLoaded = true
            profileImage = NSImage(contentsOf: profileImageURL)
        }
        return (GeneralSettings.displayName(chosen: general.profileName, fullUserName: NSFullUserName()), profileImage)
    }

    /// Saves a 96-pixel square copy, so moving or deleting the original never breaks the header.
    func setProfileImage(from url: URL?) -> Bool {
        defer { profileImageLoaded = false; accentChanged() }
        guard let url else { try? FileManager.default.removeItem(at: profileImageURL); return true }
        guard let source = NSImage(contentsOf: url), let png = Self.squarePNG(source, pixels: 96) else { return false }
        do {
            try FileManager.default.createDirectory(at: store.directory, withIntermediateDirectories: true)
            try png.write(to: profileImageURL, options: .atomic)
            return true
        } catch { return false }
    }

    private static func squarePNG(_ image: NSImage, pixels: Int) -> Data? {
        guard let cg = image.cgImage(forProposedRect: nil, context: nil, hints: nil) else { return nil }
        let side = min(cg.width, cg.height)
        guard side > 0, let crop = cg.cropping(to: CGRect(x: (cg.width - side) / 2, y: (cg.height - side) / 2, width: side, height: side)),
              let context = CGContext(data: nil, width: pixels, height: pixels, bitsPerComponent: 8, bytesPerRow: 0,
                                      space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
        context.interpolationQuality = .high
        context.draw(crop, in: CGRect(x: 0, y: 0, width: pixels, height: pixels))
        guard let scaled = context.makeImage() else { return nil }
        return NSBitmapImageRep(cgImage: scaled).representation(using: .png, properties: [:])
    }

    // MARK: Style (spec/themes.md)

    /// Reduce transparency makes a style's background opaque and takes the glass backdrop away; Reduce motion takes the
    /// pointer light away; Increase contrast draws glass as its version 1 values, which every view takes as it is built.
    func displayOptionsChanged() {
        settingsController?.refreshStyle()
        // Reduce transparency and Increase contrast put Frost in Liquid Glass's place, and take it back.
        let theme = self.theme(general.style), liquid = liquidLook()
        if theme != Palette.style || liquid != Palette.liquid {
            showStyle(theme, liquid: liquid)
            return
        }
        for surface in [self.surface] + satellites.values.map(\.surface) {
            surface.applyStyle()
            surface.parts.draw()
        }
        if Palette.style?.glass != nil || Palette.pictures != nil { accentChanged() } else { present(.none) }
    }

    /// The imported style; nil without one, when its file is missing or damaged, and at the start of a diagnostic run.
    private(set) var customTheme: NotchTheme?
    private var customThemeURL: URL { store.directory.appendingPathComponent(NotchTheme.customFileName) }
    /// The installed theme collection; nil without one, when its file is missing or damaged, and in a diagnostic run. Read the
    /// first time it is asked for: at launch only while one of its themes is selected (spec/picture-themes.md, Reading and storing).
    var collection: ThemeCollection? {
        if !collectionRead {
            collectionRead = true
            storedCollection = Runtime.diagnostics ? nil : try? ThemeCollection(contentsOf: collectionURL)
        }
        return storedCollection
    }
    private var storedCollection: ThemeCollection?
    /// Whether the collection was read (for checks: nothing is read at launch while another style is selected).
    private(set) var collectionRead = false
    private var collectionURL: URL { store.directory.appendingPathComponent(ThemeCollection.fileName) }

    // MARK: Liquid Glass (spec/themes.md, Liquid Glass (macOS))

    /// The menu bar's tone while Liquid Glass shows; nil otherwise, so nothing is observed for it.
    private var liquidTone: MenuBarTone?
    /// For checks and the debug channel: the glass did not start.
    var liquidFailed = false

    /// Why Liquid Glass cannot show now; nil when it can. Asked whatever style is selected.
    var liquidReason: LiquidGlass.Reason? {
        LiquidGlass.reason(available: LiquidBackdrop.isAvailable, reduceTransparency: DisplayOptions.reduceTransparency,
                           increaseContrast: DisplayOptions.increaseContrast, failed: liquidFailed)
    }

    /// The tone the notch's text takes on Liquid Glass, when it is selected and can show; nil otherwise. The glass starts in
    /// the menu bar's tone and macOS may turn it by itself; the text follows the tone the glass is drawn in.
    private func liquidLook() -> LiquidGlass.Tone? {
        guard general.style == LiquidGlass.style, liquidReason == nil else {
            liquidTone = nil
            return nil
        }
        if liquidTone == nil {
            liquidTone = MenuBarTone { [weak self] _ in self?.liquidToneChanged() }
        }
        LiquidBackdrop.startTone = liquidTone?.tone ?? .dark
        return surface.liquidShown ?? LiquidBackdrop.startTone
    }

    /// The menu bar's tone or the glass's changed. One tone for every display: the notch's own glass sets it.
    private func liquidToneChanged() {
        let liquid = liquidLook()
        if liquid != Palette.liquid {
            showStyle(theme(general.style), liquid: liquid)
        } else if liquid != nil {
            // The text stays; a glass that started in the other tone starts again.
            for surface in [self.surface] + satellites.values.map(\.surface) { surface.applyStyle() }
        }
    }

    /// Whether a theme file can hold the style on screen: not Default and not Liquid Glass.
    var canExport: Bool { general.style != LiquidGlass.style && theme(general.style).map { $0.pictures == nil } ?? false }

    /// The theme a saved value stands for; nil for Default, and for a `pack-N` the collection does not have. Liquid Glass is
    /// no theme: nil while it shows, Frost while it cannot.
    func theme(_ style: String) -> NotchTheme? {
        if style == LiquidGlass.style { return liquidReason == nil ? nil : NotchTheme.builtIn[LiquidGlass.standIn] }
        if style == NotchTheme.customStyle { return customTheme }
        if let index = NotchTheme.collectionIndex(style) {
            guard let themes = collection?.themes, themes.indices.contains(index) else { return nil }
            // Its pixels are decoded and checked when it shows; if that fails, Default shows and nothing is deleted.
            if let pictures = themes[index].pictures, !pictures.prepare() { return nil }
            return themes[index]
        }
        return NotchTheme.builtIn[style]
    }

    /// The style on screen. A saved Custom whose file is gone, or a `pack-N` beyond the collection, shows Default. Liquid
    /// Glass stays selected while Frost stands in.
    var style: String {
        if general.style == LiquidGlass.style { return LiquidGlass.style }
        return theme(general.style) == nil ? NotchTheme.defaultStyle : general.style
    }

    func chooseStyle(_ style: String) {
        let known = style == NotchTheme.defaultStyle || (style == LiquidGlass.style && LiquidBackdrop.isAvailable) || theme(style) != nil
        guard style != self.style, known else { return }
        Analytics.setting("style"); updateGeneral { $0.style = style }
    }

    /// Checks the file, replaces the Custom style and selects it; a `.qnotchpack` replaces the collection and selects its first
    /// theme, and Custom stays. A failure (a `ThemeError`) changes nothing: the old file is still there.
    func importTheme(from url: URL) throws {
        if url.pathExtension.lowercased() == ThemeCollection.fileExtension {
            let collection = try ThemeCollection(contentsOf: url)
            // Every picture is decoded and checked before anything is installed (spec/picture-themes.md, Reading and storing).
            guard collection.prepare() else { throw ThemeError.collection }
            do {
                try FileManager.default.createDirectory(at: store.directory, withIntermediateDirectories: true)
                try collection.write(to: collectionURL)
            } catch { throw ThemeError.save }
            Palette.style?.pictures?.release()
            storedCollection = collection
            collectionRead = true
            Analytics.record("settings", "import_style", target: "theme_collection"); Analytics.setting("style"); updateGeneral { $0.style = NotchTheme.collectionStyles[0] }
            return
        }
        let theme = try NotchTheme(contentsOf: url)
        do {
            try FileManager.default.createDirectory(at: store.directory, withIntermediateDirectories: true)
            try theme.write(to: customThemeURL)
        } catch { throw ThemeError.save }
        customTheme = theme
        Analytics.record("settings", "import_style", target: "theme_file"); Analytics.setting("style"); updateGeneral { $0.style = NotchTheme.customStyle }
    }

    /// Writes the style on screen as one theme file: version 2 for glass. A collection theme exports on its own.
    func exportTheme(to url: URL) throws {
        guard canExport, let theme = self.theme(general.style) else { throw ThemeError.export }
        do { try theme.write(to: url) } catch { throw ThemeError.export }
    }

    private func showStyle(_ theme: NotchTheme?, liquid: LiquidGlass.Tone?) {
        let accent = Palette.accent
        // Only the pictures of the theme that shows are kept decoded.
        if let old = Palette.style?.pictures, old !== theme?.pictures {
            // Stop the previous moves before changing subscriptions. Otherwise a final state
            // refresh could decode the old images again after release.
            for surface in [self.surface] + satellites.values.map(\.surface) { surface.parts.show(nil) }
            old.release()
        }
        Palette.liquid = liquid
        Palette.style = theme
        // A peek on screen keeps its line, in the new accent color.
        if let line = peekLine, peekShown, line.tint == accent {
            let next = PeekLine(symbol: line.symbol, tint: Palette.accent, leading: line.leading, trailing: line.trailing, gauge: line.gauge)
            peekLine = next
            for strip in strips { strip.buildPeek(next) }
        }
        accentChanged()
    }

    // MARK: Surface

    private func accentChanged() {
        // A picture theme follows the states; every other style reads nothing for them.
        pillStates.follow(Palette.pictures != nil)
        clearSegmentDetail()
        contentCache.removeAll()
        searchView = nil
        buildStatus()
        discardPanel()
        rebuildSurface()
    }

    /// Drops the panel (open or closing), so the next open builds it with current settings.
    private func discardPanel() {
        for view in [panelView, closingPanel] { view?.removeFromSuperview() }
        panelView = nil
        closingPanel = nil
    }

    /// Full rebuild for a display, module, or accent change. No animation.
    private func rebuildSurface() {
        syncSatellites()
        guard !activeLost, let layout else { return }
        configureSurface(layout)
        present(.none)
        updatePanelAccess()
    }

    private func configureSurface(_ layout: DisplayLayout) {
        lastLayout = layout
        var world = layout.surface(expanded: true).union(layout.surface(expanded: false, wing: 120)).insetBy(dx: -40, dy: -40)
        // A floating pill moves sideways: spanning the display, the world stays put when it is
        // dropped somewhere new, so the release spring starts exactly where the pill shows.
        if !layout.integratesCameraHousing { world = CGRect(x: layout.frame.minX - 40, y: world.minY, width: layout.frame.width + 80, height: world.height) }
        notch.configure(layout, world: world)
        measureWing()
        if let panelView { surface.place(panelView, at: layout.panelBody) }
    }

    /// Morphs the notch to the current presentation, with the panel on it.
    /// `velocity`: a released drag's speed in spring units (`Fluid.relativeVelocity`).
    private func present(_ style: NotchSurfaceView.Morph, velocity: CGFloat = 0) {
        // A drag out of the panel can end unseen; one the monitors are following is still live.
        if style == .close, lastDragPoint == nil { dragBoardHandled = NSPasteboard(name: .drag).changeCount }
        guard let layout else { return }
        surfaceRevision += 1
        let expanded = state.expanded
        let animated = notch.animates(style)
        let moving = animated && Motion.moves
        if expanded { contentRelease?.cancel(); contentRelease = nil } else { scheduleContentRelease() }
        if expanded, panelView == nil {
            if let view = closingPanel {
                // Reopened while closing: the same panel turns around from where it is on screen.
                closingPanel = nil
                panelView = view
                view.isHidden = false
                view.select(activeTab, animated: false)
                view.setPinned(general.pinned)
                view.setEditing(editing, onHome: activeTab == "home")
                showBody()
                view.setDropScreen(dropScreen)
                if moving { Motion.resume(view, duration: 0.24) } else { view.layer?.removeAllAnimations() }
            } else {
                let view = PanelView(tabs: tabs, selected: activeTab, profile: profile, pinned: general.pinned,
                                     select: { [weak self] in self?.selectTab($0) },
                                     togglePin: { [weak self] in self?.togglePin() },
                                     openSettings: { [weak self] in self?.openSettings() },
                                     toggleEdit: { [weak self] in self?.toggleEditing() },
                                     reorderTabs: { [weak self] ids in Analytics.record("shell", "reorder_tabs"); self?.updateGeneral { $0.tabOrder = LayoutOrder.reorder(ids, saved: $0.tabOrder) } })
                panelView = view
                surface.place(view, at: layout.panelBody)
                view.layoutSubtreeIfNeeded()
                showBody()
                view.setDropScreen(dropScreen)
                if animated { Motion.enter(view, delay: 0.07, duration: 0.3, up: 10) }
            }
        } else if !expanded, let view = panelView {
            panelView = nil
            closingPanel = view
            if moving {
                Motion.leave(view, duration: 0.12, up: 8) { [weak self, weak view] in
                    guard let self, let view, self.closingPanel === view else { return }
                    view.isHidden = true
                }
            } else { view.removeFromSuperview(); closingPanel = nil }
        }
        notch.partsHidden = gameActive || dropScreen != nil
        updatePictureVisibility()
        notch.morph(layout, expanded: expanded, peeking: peekShown, style: style, velocity: velocity) { [weak self] in self?.settle() }
        // Opened by a shortcut with the pointer over a clear pixel of a part: the open panel takes the pointer again.
        updatePartsPassThrough(at: NSEvent.mouseLocation)
    }

    private func settle() {
        guard let frame = expectedFrame else { return }
        notch.setFrame(frame)
        // The pointer may have been left outside the shrunken window without an exit event.
        if hoverSuppressed, !frame.containsPointer(NSEvent.mouseLocation) { hoverSuppressed = false }
        let pointer = NSEvent.mouseLocation
        if notch.hovering, !onCollapsedNotch(pointer) { setHovering(false) }
        // Entered through a morph's padding and moved onto the notch without an exit and entry.
        else if !notch.hovering, !state.expanded, !hoverSuppressed, onCollapsedNotch(pointer) { pointerEntered() }
        if !state.expanded, let closingPanel {
            closingPanel.removeFromSuperview()
            closingPanel.layer?.removeAllAnimations()
            self.closingPanel = nil
        }
        // A drag folded a pinned panel: it opens again once the dropped notch has landed.
        if reopensAfterNudge, nudgeOffset == nil {
            reopensAfterNudge = false
            if general.pinned, !state.expanded { open(keyboard: false, recordAction: false, on: activeID) }
        }
    }

    private func systemDidWake() {
        pillStates.refresh()
        resolveDisplay(); rebuildSurface()
        modules.forEach { $0.systemDidWake() }
    }

    func windowDidChangeOcclusionState(_ notification: Notification) {
        updatePictureVisibility()
    }

    private func updatePictureVisibility() {
        let visible = !activeLost && layout != nil && (renderOnly || panel.occlusionState.contains(.visible))
        surface.showsPoolMotion = visible && allowsPoolMotion && dropScreen == nil
        satellites.values.forEach { $0.updatePoolVisibility() }
        pillStates.showsMediaPart = !gameActive && dropScreen == nil &&
            ((!state.expanded && visible) || satellites.values.contains { !$0.hidden })
    }

    private func updatePanelAccess() {
        updatePictureVisibility()
        panel.alphaValue = renderOnly || activeLost ? 0 : 1
        panel.ignoresMouseEvents = renderOnly || activeLost || gameActive || partsPassThrough
    }

    // MARK: Diagnostics

    func cachedCard(_ id: String) -> NSView? { contentCache["card." + id] }
    var currentBody: NSView? { transientDetail?.view ?? contentCache[activeTab == "home" ? "home" : "tab." + activeTab] }

    func snapshot(to url: URL) throws {
        guard let view = panel.contentView else { throw CocoaError(.fileWriteUnknown) }
        try Self.snapshot(view: view, to: url)
    }

    /// The running module of this type, nil when it is off.
    func module<Module: NotchModule>(_ type: Module.Type) -> Module? { modules.lazy.compactMap { $0 as? Module }.first }

    /// Ends the peek on screen (a toast or an agent alert), so a snapshot shows the settled wings.
    func endPeek() { peekHandle?.end() }

    /// The Settings window's controller, made without showing the window.
    func makeSettings() -> SettingsController {
        if let settingsController { return settingsController }
        let controller = SettingsController(shell: self, selected: lastSettingsPage)
        settingsController = controller
        // A closed Settings window is released with its pages, and built again on the next open.
        settingsCloseObserver = NotificationCenter.default.addObserver(forName: NSWindow.willCloseNotification, object: controller.window, queue: .main) {
            [weak self] _ in DispatchQueue.main.async { self?.releaseSettings() }
        }
        return controller
    }

    private func releaseSettings() {
        guard let controller = settingsController, !controller.window.isVisible, !controller.window.isMiniaturized else { return }
        lastSettingsPage = controller.selected
        settingsCloseObserver.map(NotificationCenter.default.removeObserver)
        settingsCloseObserver = nil
        settingsController = nil
        // AppKit can keep a closed window for a while; its pages need not stay with it.
        controller.window.toolbar = nil
        controller.window.contentViewController = nil
    }

    /// Writes `view` as a PNG at `url` and its outline beside it (same name, `.txt`).
    static func snapshot(view: NSView, to url: URL, background: NSColor? = nil) throws {
        try png(of: view, background: background).write(to: url)
        try Outline.write(view: view, png: url)
    }

    /// `view` as a PNG at 2x, whatever the display's scale, over `background` (resolved in the
    /// view's appearance) when given: windows whose views draw no background of their own.
    static func png(of view: NSView, background: NSColor? = nil) throws -> Data { try png(image(of: view, background: background)) }

    /// A 2x image as PNG data, marked 144 dpi so it opens at its size in points. Safe off the main thread.
    static func png(_ image: CGImage) throws -> Data {
        let data = NSMutableData()
        guard let destination = CGImageDestinationCreateWithData(data, "public.png" as CFString, 1, nil) else { throw CocoaError(.fileWriteUnknown) }
        CGImageDestinationAddImage(destination, image, [kCGImagePropertyDPIWidth: 144, kCGImagePropertyDPIHeight: 144] as CFDictionary)
        guard CGImageDestinationFinalize(destination) else { throw CocoaError(.fileWriteUnknown) }
        return data as Data
    }

    /// `view` drawn at 2x (see `png(of:background:)`), on the main thread.
    static func image(of view: NSView, background: NSColor? = nil) throws -> CGImage {
        view.layoutSubtreeIfNeeded()
        guard var image = render(view, rect: view.bounds) else { throw CocoaError(.fileWriteUnknown) }
        if let background {
            var fill = background.cgColor
            view.effectiveAppearance.performAsCurrentDrawingAppearance { fill = background.cgColor }
            guard let context = canvas(image.width, image.height) else { throw CocoaError(.fileWriteUnknown) }
            let all = CGRect(x: 0, y: 0, width: image.width, height: image.height)
            context.setFillColor(fill)
            context.fill(all)
            context.draw(image, in: all)
            guard let flat = context.makeImage() else { throw CocoaError(.fileWriteUnknown) }
            image = flat
        }
        return image
    }

    /// `rect` of `view` at 2x. Outside the notch panel (the welcome tour's rounded, masked window),
    /// caching the view tree leaves scroll views blank: their documents are rendered on their own
    /// and drawn into their clip views. The panel's own render keeps overflowing details (slider knobs).
    private static func render(_ view: NSView, rect: NSRect) -> CGImage? {
        let width = Int((rect.width * 2).rounded(.up)), height = Int((rect.height * 2).rounded(.up))
        guard width > 0, height > 0, let bitmap = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: width, pixelsHigh: height, bitsPerSample: 8,
                                                                    samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB,
                                                                    bytesPerRow: 0, bitsPerPixel: 0) else { return nil }
        bitmap.size = rect.size
        func scrollViews(in view: NSView) -> [NSScrollView] {
            view.subviews.flatMap { child -> [NSScrollView] in (child as? NSScrollView).map { [$0] } ?? scrollViews(in: child) }
        }
        let scrolls = scrollViews(in: view).filter { !($0.window is NotchPanel) && !$0.isHiddenOrHasHiddenAncestor && $0.documentView?.isHidden == false }
        scrolls.forEach { $0.documentView?.isHidden = true }
        view.cacheDisplay(in: rect, to: bitmap)
        scrolls.forEach { $0.documentView?.isHidden = false }
        guard let base = bitmap.cgImage, !scrolls.isEmpty, let context = canvas(width, height) else { return bitmap.cgImage }
        context.draw(base, in: CGRect(x: 0, y: 0, width: width, height: height))
        for scroll in scrolls {
            let clip = scroll.contentView
            let frame = clip.convert(clip.bounds, to: view)
            guard let document = scroll.documentView, frame.intersects(rect), let image = render(document, rect: clip.documentVisibleRect) else { continue }
            let y = view.isFlipped ? rect.maxY - frame.maxY : frame.minY - rect.minY
            context.draw(image, in: CGRect(x: (frame.minX - rect.minX) * 2, y: y * 2, width: frame.width * 2, height: frame.height * 2))
        }
        return context.makeImage()
    }

    private static func canvas(_ width: Int, _ height: Int) -> CGContext? {
        CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpace(name: CGColorSpace.sRGB)!,
                  bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
    }
}
