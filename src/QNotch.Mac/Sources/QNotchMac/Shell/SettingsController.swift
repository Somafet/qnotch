import AppKit
import Carbon.HIToolbox
import QNotchMacCore
import ServiceManagement
import UniformTypeIdentifiers

final class SettingsWindow: NSWindow {
    weak var navigation: SettingsController?

    // Toolbar controls are outside the content view that the debug channel walks.
    var navigationItems: [NSToolbarItem] { toolbar?.visibleItems?.filter(\.isNavigational) ?? [] }

    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        let modifiers = event.modifierFlags.intersection([.command, .option, .control, .shift])
        if event.type == .keyDown, modifiers == .command,
           (firstResponder as? ShortcutRecorder)?.isRecording != true, let navigation {
            switch event.charactersIgnoringModifiers {
            case "[": navigation.goBack(); return true
            case "]": navigation.goForward(); return true
            // Layouts without unmodified brackets can still use the same physical keys.
            case _ where Int(event.keyCode) == kVK_ANSI_LeftBracket: navigation.goBack(); return true
            case _ where Int(event.keyCode) == kVK_ANSI_RightBracket: navigation.goForward(); return true
            default: break
            }
        }
        return super.performKeyEquivalent(with: event)
    }
}

/// Sidebar settings window, laid out like the Windows one (navigation left, titled pages of
/// label/detail/control rows right) and styled like System Settings. Follows the system appearance.
final class SettingsController: NSObject, NSTextFieldDelegate, NSToolbarDelegate {
    static let contentWidth: CGFloat = 460
    private static let sidebarWidth: CGFloat = 210
    private static let pagePadding: CGFloat = 30

    private struct Page {
        let id: String
        let title: String
        let symbol: String
        let tint: NSColor
        let make: () -> NSView
    }

    private unowned let shell: ShellController
    let window: SettingsWindow
    private(set) var selected = "general"
    private let back = NSToolbarItem(itemIdentifier: .init("settings-back"))
    private let forward = NSToolbarItem(itemIdentifier: .init("settings-forward"))
    private var past: [String] = []
    private var future: [String] = []
    private let navigation = NSStackView()
    private let scroll = NSScrollView()
    /// The page list scrolls on its own: with many features on it is taller than the window.
    private let navigationScroll = NSScrollView()
    private var rows: [String: NavRow] = [:]
    private var issue: NSTextField?
    private var issueBanner: NSView?

    init(shell: ShellController, selected: String? = nil) {
        self.shell = shell
        if let selected { self.selected = selected }
        let size = NSSize(width: Self.sidebarWidth + 1 + Self.contentWidth + Self.pagePadding * 2, height: 540)
        window = SettingsWindow(contentRect: NSRect(origin: .zero, size: size),
                                styleMask: [.titled, .closable, .miniaturizable, .fullSizeContentView], backing: .buffered, defer: false)
        super.init()
        window.title = L.t("shell.qnotch-settings")
        window.navigation = self
        window.isMovableByWindowBackground = true
        window.isReleasedWhenClosed = false
        let split = makeRoot()
        window.contentViewController = split
        window.toolbarStyle = .unified
        let toolbar = NSToolbar(identifier: .init("settings-toolbar"))
        toolbar.displayMode = .iconOnly
        toolbar.delegate = self
        window.toolbar = toolbar
        // Both panes start below the same system toolbar, whatever its height on this macOS.
        let top = (window.contentLayoutGuide as? NSLayoutGuide ?? split.view.safeAreaLayoutGuide).topAnchor
        for viewport in [navigationScroll, scroll] {
            viewport.topAnchor.constraint(equalTo: top, constant: 8).isActive = true
        }
        window.setContentSize(size)
        window.center()
    }

    /// App pages before the module sections, with extra search words (Search, Settings source).
    static let appPages: [(id: String, title: String, symbol: String, tint: NSColor, keywords: String)] = [
        ("general", L.t("settings.general.title"), "gearshape.fill", .systemGray, "display monitor motion animation preferences menu bar icon recovery reopen"),
        ("appearance", L.t("settings.appearance.title"), "paintbrush.fill", .systemPurple, "style theme background accent color name photo picture cards motion animation"),
        ("features", L.t("settings.features.title"), "square.grid.2x2.fill", .systemBlue, "modules enable disable turn on off"),
        ("hotkeys", L.t("settings.hotkeys.title"), "command", .systemIndigo, "shortcuts keyboard keys"),
        ("sounds", L.t("settings.sounds.title"), "speaker.wave.2.fill", .systemPink, "audio chime alert"),
        ("gamemode", L.t("settings.gamemode.title"), "gamecontroller.fill", .systemGreen, "games full screen fullscreen focus")
    ]

    private var pages: [Page] {
        var pages = Self.appPages.map { info in
            Page(id: info.id, title: info.title, symbol: info.symbol, tint: info.tint) { [unowned self] in self.appPage(info.id) }
        }
        for section in shell.registries.settingsSections.items {
            pages.append(Page(id: "module." + section.id, title: section.title, symbol: section.symbol, tint: section.tint, make: section.makeView))
        }
        pages.append(Page(id: "about", title: L.t("settings.about.title"), symbol: "info.circle.fill", tint: .systemGray) { [unowned self] in self.aboutPage() })
        return pages
    }

    func show(page: String? = nil) {
        prepare(page: page)
        NSApp.activate(ignoringOtherApps: true)
        if window.isMiniaturized { window.deminiaturize(nil) }
        window.makeKeyAndOrderFront(nil)
    }

    /// Resolve a link before the first display so it doesn't create a visit to General.
    func prepare(page: String?) {
        rebuildNavigation()
        select(page.flatMap { rows[$0] == nil ? nil : $0 } ?? selected)
    }

    /// A shortcut changed (recorded, taken by another app, or a module was turned off).
    func refreshShortcuts() { if window.isVisible, selected == "hotkeys", !recording { select("hotkeys") } }
    private var recording: Bool { window.firstResponder is ShortcutRecorder }

    func refreshDisplays() {
        refreshIssue()
        if window.isVisible, selected == "general" { select("general") }
    }

    func refreshIssue() {
        let text = [shell.displayMessage, shell.store.problem ?? ""].filter { !$0.isEmpty }.joined(separator: "\n")
        issue?.stringValue = text
        issueBanner?.isHidden = text.isEmpty
    }

    // MARK: Structure

    func toolbarDefaultItemIdentifiers(_ toolbar: NSToolbar) -> [NSToolbarItem.Identifier] {
        [.sidebarTrackingSeparator, back.itemIdentifier, forward.itemIdentifier, .flexibleSpace]
    }

    func toolbarAllowedItemIdentifiers(_ toolbar: NSToolbar) -> [NSToolbarItem.Identifier] {
        toolbarDefaultItemIdentifiers(toolbar)
    }

    func toolbar(_ toolbar: NSToolbar, itemForItemIdentifier id: NSToolbarItem.Identifier,
                 willBeInsertedIntoToolbar flag: Bool) -> NSToolbarItem? {
        guard id == back.itemIdentifier || id == forward.itemIdentifier else { return nil }
        let previous = id == back.itemIdentifier
        let item = previous ? back : forward
        item.label = previous ? L.t("settings.navigation.back") : L.t("settings.navigation.forward")
        item.toolTip = item.label
        item.image = NSImage(systemSymbolName: previous ? "chevron.backward" : "chevron.forward", accessibilityDescription: item.label)
        item.isNavigational = true
        item.autovalidates = false
        item.target = self
        item.action = previous ? #selector(goBack) : #selector(goForward)
        return item
    }

    private func makeRoot() -> NSSplitViewController {
        let split = NSSplitViewController()
        split.splitView.isVertical = true
        split.splitView.dividerStyle = .thin
        let sidebarController = NSViewController()
        let sidebar = NSView()
        sidebarController.view = sidebar
        let item = NSSplitViewItem(sidebarWithViewController: sidebarController)
        item.canCollapse = false
        item.minimumThickness = Self.sidebarWidth
        item.maximumThickness = Self.sidebarWidth
        split.addSplitViewItem(item)
        navigation.orientation = .vertical
        navigation.alignment = .leading
        navigation.spacing = 2
        let content = NSView()
        content.wantsLayer = true
        let detail = NSViewController()
        detail.view = content
        split.addSplitViewItem(NSSplitViewItem(viewController: detail))
        let list = FlippedView()
        list.translatesAutoresizingMaskIntoConstraints = false
        embed(navigation, in: list, inset: NSEdgeInsets(top: 0, left: 10, bottom: 14, right: 10), fill: true)
        // Use the window's safe area once. AppKit otherwise adds title-bar insets to the documents too.
        navigationScroll.automaticallyAdjustsContentInsets = false
        scroll.automaticallyAdjustsContentInsets = false
        navigationScroll.drawsBackground = false
        navigationScroll.hasVerticalScroller = true
        navigationScroll.autohidesScrollers = true
        navigationScroll.translatesAutoresizingMaskIntoConstraints = false
        navigationScroll.documentView = list
        sidebar.addSubview(navigationScroll)
        scroll.drawsBackground = false
        scroll.hasVerticalScroller = true
        scroll.autohidesScrollers = true
        scroll.translatesAutoresizingMaskIntoConstraints = false
        content.addSubview(scroll)
        NSLayoutConstraint.activate([
            navigationScroll.leadingAnchor.constraint(equalTo: sidebar.leadingAnchor),
            navigationScroll.trailingAnchor.constraint(equalTo: sidebar.trailingAnchor),
            navigationScroll.bottomAnchor.constraint(equalTo: sidebar.bottomAnchor),
            list.leadingAnchor.constraint(equalTo: navigationScroll.contentView.leadingAnchor),
            list.trailingAnchor.constraint(equalTo: navigationScroll.contentView.trailingAnchor),
            list.topAnchor.constraint(equalTo: navigationScroll.contentView.topAnchor),
            scroll.leadingAnchor.constraint(equalTo: content.leadingAnchor), scroll.trailingAnchor.constraint(equalTo: content.trailingAnchor),
            scroll.bottomAnchor.constraint(equalTo: content.bottomAnchor)
        ])
        return split
    }

    private func rebuildNavigation() {
        navigation.arrangedSubviews.forEach { $0.removeFromSuperview() }
        rows.removeAll()
        let pages = pages
        let available = Set(pages.map(\.id))
        past.removeAll { !available.contains($0) }
        future.removeAll { !available.contains($0) }
        if !available.contains(selected) { selected = "general" }
        for (index, page) in pages.enumerated() {
            let id = page.id
            let item = NavRow(title: page.title, symbol: page.symbol, tint: page.tint) { [weak self] in
                guard let self, self.selected != id else { return }
                self.select(id)
            }
            item.identifier = NSUserInterfaceItemIdentifier("settings-nav-" + page.id.replacingOccurrences(of: "module.", with: ""))
            navigation.addArrangedSubview(item)
            item.widthAnchor.constraint(equalTo: navigation.widthAnchor).isActive = true
            rows[page.id] = item
            // Gaps separate app pages, module pages and About, as in System Settings.
            let next = index + 1 < pages.count ? pages[index + 1].id : nil
            if page.id == Self.appPages.last?.id || next == "about" { navigation.setCustomSpacing(14, after: item) }
        }
    }

    func select(_ id: String) {
        guard let page = pages.first(where: { $0.id == id }) else { return }
        if scroll.documentView != nil, id != selected {
            past.append(selected)
            future.removeAll()
        }
        display(page)
    }

    @objc fileprivate func goBack() {
        while let id = past.popLast() {
            if let page = pages.first(where: { $0.id == id }) {
                future.append(selected)
                display(page)
                return
            }
        }
        back.isEnabled = false
    }

    @objc fileprivate func goForward() {
        while let id = future.popLast() {
            if let page = pages.first(where: { $0.id == id }) {
                past.append(selected)
                display(page)
                return
            }
        }
        forward.isEnabled = false
    }

    private func display(_ page: Page, snapshot: Bool = false) {
        let id = page.id
        let changed = selected != id
        selected = id
        if !snapshot {
            // Disabling a feature can bring two visits to the same section together.
            while past.last == id { past.removeLast() }
            while future.last == id { future.removeLast() }
            back.isEnabled = !past.isEmpty
            forward.isEnabled = !future.isEmpty
        }
        window.title = page.title
        for (key, row) in rows { row.isSelected = key == id }
        if let row = rows[id] {
            navigationScroll.layoutSubtreeIfNeeded()
            row.scrollToVisible(row.bounds)
        }
        issue = nil
        issueBanner = nil
        let content = Palette.plain(page.make) // a style does not color Settings (spec/themes.md)
        let document = FlippedView()
        document.translatesAutoresizingMaskIntoConstraints = false
        content.translatesAutoresizingMaskIntoConstraints = false
        document.addSubview(content)
        scroll.documentView = document
        NSLayoutConstraint.activate([
            // Keep the form centered even when the system reserves width for a scroll bar.
            content.centerXAnchor.constraint(equalTo: document.centerXAnchor),
            content.widthAnchor.constraint(equalToConstant: Self.contentWidth),
            content.topAnchor.constraint(equalTo: document.topAnchor),
            content.bottomAnchor.constraint(lessThanOrEqualTo: document.bottomAnchor, constant: -30),
            document.leadingAnchor.constraint(equalTo: scroll.contentView.leadingAnchor),
            document.trailingAnchor.constraint(equalTo: scroll.contentView.trailingAnchor),
            document.topAnchor.constraint(equalTo: scroll.contentView.topAnchor)
        ])
        refreshIssue()
        if changed {
            scroll.contentView.scroll(to: .zero)
            scroll.reflectScrolledClipView(scroll.contentView)
        }
    }

    // MARK: Pages

    private func page(subtitle: String? = nil, _ groups: [NSView]) -> NSView {
        var views: [NSView] = []
        if let subtitle {
            let note = label(subtitle, size: 12, color: .secondaryLabelColor)
            note.preferredMaxLayoutWidth = Self.contentWidth
            views.append(note)
        }
        return column(views + groups, spacing: 22)
    }

    private static func displayDetail(all: Bool) -> String {
        all ? L.t("settings.general.all-displays.hint") : L.t("settings.general.monitor.hint")
    }

    private func generalPage() -> NSView {
        let width = Self.contentWidth
        var titles = [L.t("settings.general.main-display")]
        var ids: [UInt32?] = [nil]
        for (index, screen) in NSScreen.screens.enumerated() {
            titles.append("\(screen.localizedName) (\(index + 1))")
            ids.append(ShellController.displayID(screen))
        }
        if let selected = shell.general.displayID, !ids.contains(where: { $0 == selected }) {
            titles.append(L.t("settings.general.disconnected-display"))
            ids.append(selected)
        }
        var all: Int?
        if NSScreen.screens.count > 1 || shell.general.allDisplays {
            all = NSScreen.screens.count + 1
            titles.insert(L.t("settings.general.all-displays"), at: NSScreen.screens.count + 1)
            ids.insert(nil, at: NSScreen.screens.count + 1)
        }
        let single = ids.firstIndex(where: { $0 == shell.general.displayID }) ?? 0
        var displayDetail: NSTextField?
        let picker = ActionPopUp(L.t("settings.general.display-for-qnotch"), items: titles, selected: shell.general.allDisplays ? all ?? single : single) { [weak self] index in
            Analytics.setting("display")
            self?.shell.updateGeneral {
                $0.allDisplays = index == all
                if index != all { $0.displayID = ids[index] }
            }
            displayDetail?.stringValue = Self.displayDetail(all: index == all)
            self?.refreshIssue()
        }
        picker.identifier = NSUserInterfaceItemIdentifier("display")
        let hover = SettingsSlider(L.t("settings.general.hover-delay"), target: "hover_delay", value: shell.general.hoverDelayMs, range: GeneralSettings.hoverRange, step: 10) { [weak self] value in
            self?.shell.updateGeneral { $0.hoverDelayMs = value }
        }
        let leave = SettingsSlider(L.t("settings.general.close-delay"), target: "close_delay", value: shell.general.closeDelayMs, range: GeneralSettings.closeRange, step: 50) { [weak self] value in
            self?.shell.updateGeneral { $0.closeDelayMs = value }
        }
        // Rows that only matter for hover opening; hidden (not disabled) while Open on is Click.
        var hoverOnly: [NSView] = []
        var hoverDetail: NSTextField?
        let openOn = ActionPopUp(L.t("settings.general.open-on"), items: [L.t("settings.general.hover"), L.t("settings.general.click")], selected: shell.general.openOnClick ? 1 : 0) { [weak self] index in
            guard let self, self.shell.general.openOnClick != (index == 1) else { return }
            Analytics.setting("open_on"); self.shell.updateGeneral { $0.openOnClick = index == 1 }
            hoverOnly.forEach { $0.isHidden = index == 1 }
            hoverDetail?.stringValue = Self.hoverDelayDetail(click: index == 1)
        }
        openOn.identifier = NSUserInterfaceItemIdentifier("open-on")
        let segmentHover = ActionSwitch(L.t("settings.general.open-hovered-feature"), value: shell.general.hoverOpensSegment) { [weak self] value in
            Analytics.setting("hover_opens_segment", enabled: value); self?.shell.updateGeneral { $0.hoverOpensSegment = value }
        }
        segmentHover.identifier = NSUserInterfaceItemIdentifier("hover-opens-segment")
        let pin = ActionSwitch(L.t("settings.general.keep-panel-open"), value: shell.general.pinned) { [weak self] _ in self?.shell.togglePin() }
        let menuBar = ActionSwitch(L.t("settings.general.show-menu-bar-icon"), value: shell.general.showMenuBarIcon) { [weak self] value in
            Analytics.setting("menu_bar_icon", enabled: value); self?.shell.updateGeneral { $0.showMenuBarIcon = value }
        }
        menuBar.identifier = NSUserInterfaceItemIdentifier("show-menu-bar-icon")
        let hideFromCapture = ActionSwitch(L.t("settings.general.hide-from-screen-sharing"), value: shell.general.hideFromCapture) { [weak self] value in
            Analytics.setting("hide_from_capture", enabled: value); self?.shell.updateGeneral { $0.hideFromCapture = value }
        }
        hideFromCapture.identifier = NSUserInterfaceItemIdentifier("hide-from-capture")
        let usage = ActionSwitch(L.t("settings.general.share-usage-data"), value: shell.general.shareUsageData && !Analytics.forcedOff) { [weak self] value in
            self?.shell.updateGeneral { $0.shareUsageData = value }
        }
        usage.isEnabled = !Analytics.forcedOff
        usage.identifier = NSUserInterfaceItemIdentifier("share-usage-data")
        let segmentRow = settingsRow(L.t("settings.general.open-hovered-feature"), detail: L.t("settings.general.open-hovered-feature.hint"), control: segmentHover, width: width)
        let leaveRow = settingsRow(L.t("settings.general.close-delay"), detail: L.t("settings.general.close-delay.hint"), control: leave, width: width)
        hoverOnly = [segmentRow, leaveRow]
        hoverOnly.forEach { $0.isHidden = shell.general.openOnClick }
        return page([
            banner(),
            settingsGroup([
                languageRow(width: width),
                settingsRow(L.t("settings.general.monitor"), detail: Self.displayDetail(all: shell.general.allDisplays), control: picker, width: width) { displayDetail = $0 },
                settingsRow(L.t("settings.general.show-menu-bar-icon"), detail: L.t("settings.general.show-menu-bar-icon.hint"), control: menuBar, width: width)
            ], width: width),
            settingsGroup([
                settingsRow(L.t("settings.general.open-on"), detail: L.t("settings.general.open-on.hint"), control: openOn, width: width),
                settingsRow(L.t("settings.general.hover-delay"), detail: Self.hoverDelayDetail(click: shell.general.openOnClick), control: hover, width: width) { hoverDetail = $0 },
                segmentRow,
                leaveRow,
                settingsRow(L.t("settings.general.keep-panel-open"), detail: L.t("settings.general.keep-panel-open.hint"), control: pin, width: width)
            ], header: L.t("settings.general.panel"), width: width),
            settingsGroup([loginRow(width: width)], width: width),
            settingsGroup([settingsRow(L.t("settings.general.hide-from-screen-sharing"), detail: L.t("settings.general.hide-from-screen-sharing.hint"), control: hideFromCapture, width: width)], width: width),
            setupGroup(width: width),
            settingsGroup([settingsRow(L.t("settings.general.share-usage-data"), control: usage, width: width)], width: width)
        ])
    }

    /// With Open on Click the hover delay only applies to files dragged onto the notch.
    private static func hoverDelayDetail(click: Bool) -> String {
        click ? L.t("settings.general.how-long-files-dragged-onto-the")
              : L.t("settings.general.how-long-the-pointer-must-rest")
    }

    // MARK: Setup codes

    private var setupSnapshot: SetupCode.Snapshot {
        let store = shell.store
        return SetupCode.Snapshot(general: shell.general, gameMode: shell.gameMode.settings,
                                  timer: store.load("timer", default: TimerSettings()), weather: store.load("weather", default: WeatherSettings()),
                                  notifications: store.load("notifications", default: NotificationSettings()),
                                  ai: store.load("ai", default: AiSettings()), agents: store.load("agents", default: AgentsSettings()),
                                  headphones: store.load("headphones", default: HeadphonesSettings()),
                                  stats: store.load("stats", default: StatsSettings()))
    }
    /// The code Check accepted. Apply reads it again, against the settings as they are then.
    private var checkedSetupCode: String?

    private func setupGroup(width: CGFloat) -> NSView {
        // Results replace their row's own detail, so there is no separate (often empty) note row.
        let shareDetail = L.t("settings.general.share-your-setup.hint")
        var shared: NSTextField?
        var note: NSTextField?
        let copy = actionButton(L.t("settings.general.copy-code")) { [weak self] in
            Analytics.record("settings", "setup_export")
            guard let self else { return }
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setString(SetupCode.export(self.setupSnapshot), forType: .string)
            shared?.stringValue = L.t("settings.general.copied-paste-it-into-qnotch-on")
            DispatchQueue.main.asyncAfter(deadline: .now() + 4) { [weak shared] in shared?.stringValue = shareDetail }
        }
        let field = NSTextField()
        field.placeholderString = "qnotch-setup-1:…"
        field.widthAnchor.constraint(equalToConstant: 200).isActive = true
        field.setAccessibilityLabel(L.t("settings.general.setup-code"))
        let apply = actionButton(L.t("settings.general.apply-and-restart")) { [weak self] in self?.applySetup() }
        apply.isEnabled = false
        let check = actionButton(L.t("settings.general.check")) { [weak self, weak field, weak apply] in
            Analytics.record("settings", "setup_check")
            guard let self, let field else { return }
            do {
                let code = field.stringValue
                let plan = try SetupCode.read(code, current: self.setupSnapshot, modules: ModuleList.all.map(\.id))
                self.checkedSetupCode = code
                let on: [String] = plan.turnsOn.compactMap { id in ModuleList.all.first { $0.id == id }?.title }
                let changes: String = L.t("settings.general.changes", plan.titles.joined(separator: ", "))
                let extra: String = on.isEmpty ? "" : " " + L.t("settings.general.turns-on", on.joined(separator: ", "))
                note?.stringValue = changes + extra
                apply?.isEnabled = true
            } catch {
                self.checkedSetupCode = nil
                note?.stringValue = (error as? SetupCode.Failure)?.message ?? L.t("settings.general.setup-code.this-code-could-not-be-read")
                apply?.isEnabled = false
            }
        }
        let applyRow = settingsRow("", detail: L.t("settings.general.check-a-code-to-see-what"), control: apply, width: width) { note = $0 }
        return settingsGroup([
            settingsRow(L.t("settings.general.share-your-setup"), detail: shareDetail, control: copy, width: width) { shared = $0 },
            settingsRow(L.t("settings.general.apply-a-setup-code"), control: row([field, check], spacing: 6), width: width),
            applyRow
        ], width: width)
    }

    private func applySetup() { Analytics.record("settings", "setup_apply");
        guard let code = checkedSetupCode, let s = Self.setupToApply(code, current: setupSnapshot, modules: ModuleList.all.map(\.id)) else { return }
        let store = shell.store
        store.save("general", s.general)
        store.save("gamemode", s.gameMode)
        store.save("timer", s.timer)
        store.save("weather", s.weather)
        store.save("notifications", s.notifications)
        store.save("ai", s.ai)
        store.save("agents", s.agents)
        store.save("headphones", s.headphones)
        store.save("stats", s.stats)
        Self.relaunch()
    }

    /// What Apply writes: the checked code read again against the settings as they are now. A setting changed since
    /// Check (the language, the pin, a hotkey) that the code does not carry must not be written back with its old value.
    static func setupToApply(_ code: String, current: SetupCode.Snapshot, modules: [String]) -> SetupCode.Snapshot? {
        (try? SetupCode.read(code, current: current, modules: modules))?.result
    }

    /// Language (spec/localization.md): System default, then every language by its own name. The choice is saved at
    /// once and applies after a restart; while it differs from the one this run started with, a Restart Now link shows
    /// after the pop-up. A local preference, never part of setup codes.
    private func languageRow(width: CGFloat) -> NSView {
        let languages = L.languages
        let codes = [""] + languages.map(\.code)
        let saved = L.known(shell.general.language) ?? ""
        let restart = HoverButton(L.t("settings.general.language.restart"), style: .link) { Self.relaunch() }
        restart.identifier = NSUserInterfaceItemIdentifier("language-restart")
        restart.isHidden = saved == L.startChoice
        let picker = ActionPopUp(L.t("settings.general.language"), items: [L.t("settings.general.language.system-default")] + languages.map(\.name),
                                 selected: codes.firstIndex(of: saved) ?? 0) { [weak self, weak restart] index in
            self?.shell.updateGeneral { $0.language = codes[index] }
            restart?.isHidden = codes[index] == L.startChoice
        }
        picker.identifier = NSUserInterfaceItemIdentifier("language")
        return settingsRow(L.t("settings.general.language"), detail: L.t("settings.general.language.hint"), control: row([picker, restart], spacing: 10), width: width)
    }

    /// Starts a new copy once this one has quit (one instance per data folder). The helper waits
    /// for this process to exit, which releases instance.lock, rather than for a fixed time;
    /// a slow teardown must not leave the new copy exiting as "already running".
    static func relaunch() { Analytics.record("shell", "restart");
        let bundle = Bundle.main.bundlePath
        var command = "i=0; while kill -0 \"$1\" 2>/dev/null && [ $i -lt 300 ]; do sleep 0.1; i=$((i+1)); done; /usr/bin/open -n \"$0\""
        var arguments = [bundle, String(ProcessInfo.processInfo.processIdentifier)]
        if let directory = ProcessInfo.processInfo.environment["QNOTCH_MAC_DATA_DIR"] ?? {
            let args = ProcessInfo.processInfo.arguments
            return args.firstIndex(of: "--data-dir").flatMap { $0 + 1 < args.count ? args[$0 + 1] : nil }
        }() {
            command += " --args --data-dir \"$2\""
            arguments.append(directory)
        }
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/bin/sh")
        process.arguments = ["-c", command] + arguments
        try? process.run()
        NSApp.terminate(nil)
    }

    private func loginRow(width: CGFloat) -> NSView {
        let service = SMAppService.mainApp
        let status = service.status
        let toggle = ActionSwitch(L.t("settings.general.start-with-windows"), value: status == .enabled || status == .requiresApproval) { [weak self] value in
            Analytics.setting("login", enabled: value)
            do {
                if value { try service.register() } else { try service.unregister() }
            } catch {
                let alert = NSAlert()
                alert.messageText = value ? L.t("settings.general.qnotch-could-not-be-added-to") : L.t("settings.general.qnotch-could-not-be-removed-from")
                alert.informativeText = L.t("settings.general.you-can-manage-login-items-in")
                if let window = self?.window { alert.beginSheetModal(for: window) }
            }
            self?.select("general")
        }
        var detail = L.t("settings.general.start-with-windows.hint")
        var control: NSView = toggle
        if status == .requiresApproval {
            detail = L.t("settings.general.waiting-for-your-approval-in-system")
            let open = NSButton(title: L.t("settings.general.open-login-items"), target: nil, action: nil)
            open.bezelStyle = .rounded
            open.target = self
            open.action = #selector(openLoginItems)
            control = row([open, toggle], spacing: 8)
        }
        return settingsRow(L.t("settings.general.start-with-windows"), detail: detail, control: control, width: width)
    }

    @objc private func openLoginItems() { Analytics.record("settings", "open_login_items"); SMAppService.openSystemSettingsLoginItems() }

    // MARK: Style (spec/themes.md)

    private weak var stylePicker: StylePicker?
    /// Shown with Default only: a style brings its own accent color.
    private weak var accentRow: NSView?

    /// The Style row as the shell shows it now: Reduce transparency and Increase contrast can put Frost in Liquid Glass's place.
    func refreshStyle() {
        stylePicker?.show(shell.style, custom: shell.customTheme, collection: shell.collection?.themes ?? [], canExport: shell.canExport,
                          liquidReason: shell.liquidReason)
        accentRow?.isHidden = shell.style != NotchTheme.defaultStyle
    }

    private func chooseStyle(_ style: String) {
        stylePicker?.error = nil
        shell.chooseStyle(style)
        refreshStyle()
    }

    private static let themeTypes = [UTType(filenameExtension: NotchTheme.fileExtension) ?? .data]
    /// Import takes a theme file or a theme collection.
    private static let importTypes = themeTypes + [UTType(filenameExtension: ThemeCollection.fileExtension) ?? .data]

    private func chooseTheme() {
        stylePicker?.error = nil
        let panel = NSOpenPanel()
        panel.title = L.t("settings.appearance.style.choose")
        // A sheet shows no title; its message is in that place.
        panel.message = panel.title
        panel.allowedContentTypes = Self.importTypes
        panel.allowsMultipleSelection = false
        panel.canChooseDirectories = false
        panel.beginSheetModal(for: window) { [weak self] response in self?.importTheme(from: response == .OK ? panel.url : nil) }
    }

    private func saveTheme() {
        stylePicker?.error = nil
        guard shell.canExport, let theme = shell.theme(shell.style) else { return }
        let panel = NSSavePanel()
        panel.allowedContentTypes = Self.themeTypes
        panel.canCreateDirectories = true
        panel.isExtensionHidden = false
        panel.nameFieldStringValue = "QNotch \(theme.name).\(NotchTheme.fileExtension)"
        panel.beginSheetModal(for: window) { [weak self] response in self?.exportTheme(to: response == .OK ? panel.url : nil) }
    }

    /// The open dialog's answer; nil when it was cancelled.
    func importTheme(from url: URL?) {
        guard let url else { return }
        do { try shell.importTheme(from: url) } catch { stylePicker?.error = error as? ThemeError ?? .read }
        refreshStyle()
    }

    /// The save dialog's answer; nil when it was cancelled.
    func exportTheme(to url: URL?) {
        guard let url else { return }
        do { try shell.exportTheme(to: url) } catch { stylePicker?.error = .export }
    }

    private func appearancePage() -> NSView {
        let width = Self.contentWidth
        let style = StylePicker(width: width, choose: { [weak self] in self?.chooseStyle($0) }, importing: { [weak self] in self?.chooseTheme() },
                                exporting: { [weak self] in self?.saveTheme() })
        let accent = AccentPicker(selected: shell.general.accent) { [weak self] value in
            // Clicking the selected color changes nothing and records nothing (spec/analytics.md).
            guard let self, value != self.shell.general.accent else { return }
            Analytics.setting("accent"); self.shell.updateGeneral { $0.accent = value }
            self.select("appearance")
        }
        let motion = ActionSwitch(L.t("settings.appearance.reduce-motion"), value: shell.general.reduceMotion) { [weak self] value in
            Analytics.setting("reduce_motion", enabled: value); self?.shell.updateGeneral { $0.reduceMotion = value }
        }
        let name = NSTextField(string: shell.general.profileName ?? "")
        name.placeholderString = GeneralSettings.displayName(chosen: nil, fullUserName: NSFullUserName())
        name.setAccessibilityLabel(L.t("settings.appearance.display-name"))
        name.widthAnchor.constraint(equalToConstant: 160).isActive = true
        name.target = self
        name.action = #selector(nameChanged(_:))
        name.delegate = self
        let choose = NSButton(title: L.t("settings.appearance.choose-image"), target: self, action: #selector(chooseProfileImage))
        choose.bezelStyle = .rounded
        let remove = NSButton(title: L.t("settings.appearance.remove"), target: self, action: #selector(removeProfileImage))
        remove.bezelStyle = .rounded
        remove.isHidden = shell.profile.image == nil
        var photoControls: [NSView] = [remove, choose]
        if let image = shell.profile.image {
            let preview = NSImageView(image: image)
            preview.wantsLayer = true
            preview.layer?.cornerRadius = 14
            preview.layer?.masksToBounds = true
            size(preview, width: 28, height: 28)
            photoControls.insert(preview, at: 0)
        }
        var cards: [NSView] = shell.registries.cards.items.map { card in
            let toggle = ActionSwitch(card.title, value: shell.general.isCardVisible(card.id)) { [weak self] value in
                Analytics.setting("card_visibility", enabled: value); self?.shell.updateGeneral { $0.setCardVisible(card.id, value) }
            }
            return settingsRow(card.title, control: toggle, width: width)
        }
        if cards.isEmpty { cards = [settingsRow(L.t("settings.appearance.no-cards"), detail: L.t("settings.appearance.no-cards.hint"), width: width)] }
        let accentRow = settingsRow(L.t("settings.appearance.accent-color"), detail: L.t("settings.appearance.accent-color.hint"), control: accent, width: width)
        stylePicker = style
        self.accentRow = accentRow
        refreshStyle()
        return page([
            settingsGroup([
                style,
                accentRow,
                settingsRow(L.t("settings.appearance.reduce-motion"), detail: L.t("settings.appearance.reduce-motion.hint"), control: motion, width: width)
            ], footer: L.t("settings.appearance.the-notch-is-always-dark-like"), width: width),
            settingsGroup([
                settingsRow(L.t("settings.appearance.display-name"), detail: L.t("settings.appearance.display-name.hint"), control: name, width: width),
                settingsRow(L.t("settings.appearance.profile-image"), detail: L.t("settings.appearance.a-picture-for-the-panel-header"), control: row(photoControls, spacing: 8), width: width)
            ], header: L.t("settings.appearance.profile"), width: width),
            settingsGroup(cards, header: L.t("settings.appearance.home-cards"), footer: L.t("settings.appearance.hidden-cards-keep-their-slot-and"), width: width)
        ])
    }

    @objc private func nameChanged(_ sender: NSTextField) {
        let value = sender.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)
        let next: String? = value.isEmpty ? nil : String(value.prefix(40))
        guard next != shell.general.profileName else { return }
        Analytics.setting("profile_name"); shell.updateGeneral { $0.profileName = next }
    }

    @objc private func chooseProfileImage() { Analytics.record("settings", "choose_photo");
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.png, .jpeg, .heic, .tiff, .bmp, .webP].compactMap { $0 }
        panel.allowsMultipleSelection = false
        panel.message = L.t("settings.appearance.choose-a-profile-picture")
        panel.beginSheetModal(for: window) { [weak self] response in
            guard let self, response == .OK, let url = panel.url else { return }
            if !self.shell.setProfileImage(from: url) {
                let alert = NSAlert()
                alert.messageText = L.t("settings.appearance.that-picture-could-not-be-used")
                alert.informativeText = L.t("settings.appearance.choose-a-png-jpeg-heic-or")
                alert.beginSheetModal(for: self.window)
            }
            self.select("appearance")
        }
    }

    @objc private func removeProfileImage() { Analytics.record("settings", "remove_photo");
        _ = shell.setProfileImage(from: nil)
        select("appearance")
    }

    private func appPage(_ id: String) -> NSView {
        switch id {
        case "features": return featuresPage()
        case "hotkeys": return hotkeysPage()
        case "sounds": return soundsPage()
        case "appearance": return appearancePage()
        case "gamemode": return gameModePage()
        default: return generalPage()
        }
    }

    private func featuresPage() -> NSView {
        let width = Self.contentWidth
        let groups = ModuleList.all.map { info -> NSView in
            let toggle = ActionSwitch(L.t("settings.features.enable", info.title), value: shell.general.isEnabled(info.id)) { [weak self] value in
                guard let self else { return }
                Analytics.record("settings", "change_feature", target: Analytics.canonical(info.id), enabled: value); self.shell.updateGeneral { $0.setEnabled(info.id, value) }
                if value { info.turnedOn?() }
                self.rebuildNavigation()
                let origin = self.scroll.contentView.bounds.origin
                self.select("features")
                self.scroll.contentView.scroll(to: origin)
                self.scroll.reflectScrolledClipView(self.scroll.contentView)
            }
            toggle.identifier = NSUserInterfaceItemIdentifier("feature-" + info.id)
            var rows = [featureRow(info.title, detail: info.detail, symbol: info.symbol, tint: info.tint, control: toggle, width: width)]
            // Use the actual owner registries: no duplicate list of module capabilities or assumptions
            // that a contribution's id equals its owner (System/stats and Files/filetray do not).
            let cards = shell.registries.cards.items.filter { shell.registries.cards.owner(of: $0.id) == info.id }
            for card in cards {
                let title = cards.count == 1 ? L.t("settings.features.show-on-home") : L.t("settings.features.show-card-on-home", card.title)
                let show = ActionSwitch(L.t("settings.features.feature-option", info.title, title), value: shell.general.isCardVisible(card.id)) { [weak self] value in
                    Analytics.setting("card_visibility", enabled: value); self?.shell.updateGeneral { $0.setCardVisible(card.id, value) }
                }
                show.identifier = NSUserInterfaceItemIdentifier("feature-home-" + card.id)
                rows.append(settingsRow(title, control: show, width: width))
            }
            let tabs = shell.registries.tabs.items.filter { shell.registries.tabs.owner(of: $0.id) == info.id }
            for tab in tabs {
                let title = tabs.count == 1 ? L.t("settings.features.show-as-a-tab") : L.t("settings.features.show-tab-as-a-tab", tab.title)
                let show = ActionSwitch(L.t("settings.features.feature-option", info.title, title), value: shell.general.isTabVisible(tab.id)) { [weak self] value in
                    Analytics.setting("tab_visibility", enabled: value); self?.shell.updateGeneral { $0.setTabVisible(tab.id, value) }
                }
                show.identifier = NSUserInterfaceItemIdentifier("feature-tab-" + tab.id)
                rows.append(settingsRow(title, control: show, width: width))
            }
            if !shell.registries.segments.ids(owner: info.id).isEmpty {
                let title = L.t("settings.features.show-in-the-notch")
                let show = ActionSwitch(L.t("settings.features.feature-option", info.title, title), value: shell.general.isNotchVisible(info.id)) { [weak self] value in
                    Analytics.setting("notch_visibility", enabled: value); self?.shell.updateGeneral { $0.setNotchVisible(info.id, value) }
                }
                show.identifier = NSUserInterfaceItemIdentifier("feature-notch-" + info.id)
                rows.append(settingsRow(title, control: show, width: width))
            }
            return settingsGroup(rows, footer: shell.general.isEnabled(info.id) ? nil : L.t("settings.features.enable-this-feature-to-choose-where"), width: width)
        }
        return page(subtitle: L.t("settings.features.enable-a-feature-then-choose-where"), groups)
    }

    private func hotkeysPage() -> NSView {
        let width = Self.contentWidth
        func rows(_ shortcuts: [ShortcutRegistry.Shortcut]) -> [NSView] { shortcuts.map { shortcut -> NSView in
            let recorder = ShortcutRecorder(registry: shell.shortcuts, id: shortcut.id)
            recorder.finished = { [weak self] in self?.select("hotkeys") }
            let resetLabel = shortcut.defaultCombo.map { L.t("settings.hotkeys.reset-shortcut-to", shortcut.title, $0.display) } ?? L.t("settings.hotkeys.reset-shortcut-to-off", shortcut.title)
            let reset = HoverButton(symbol: "arrow.uturn.backward", style: .icon, symbolSize: 12, label: resetLabel) { [weak self] in
                self?.shell.shortcuts.reset(shortcut.id)
                self?.select("hotkeys")
            }
            reset.tint = .secondaryLabelColor
            reset.isHidden = shortcut.combo == shortcut.defaultCombo
            var notes = shortcut.hint.isEmpty ? [] : [shortcut.hint]
            if let owner = shortcut.usedBy { notes.append(L.t("settings.hotkeys.used-by", owner)) }
            else if shortcut.taken { notes.append(L.t("settings.hotkeys.taken-by-another-app-pick-another")) }
            else if shortcut.isTab, !shortcut.enabled, shortcut.combo != nil { notes.append(L.t("settings.hotkeys.tab-hidden-in-features-the-key")) }
            return settingsRow(shortcut.title, detail: notes.isEmpty ? nil : notes.joined(separator: " "), control: row([reset, recorder], spacing: 4), width: width)
        } }
        let items = shell.shortcuts.items, tabs = items.filter(\.isTab)
        var groups = [settingsGroup(rows(items.filter { !$0.isTab }), footer: L.t("settings.hotkeys.hotkeys-work-from-any-app-without"), width: width)]
        if !tabs.isEmpty {
            groups.append(settingsGroup(rows(tabs), header: L.t("shell.tabs"), footer: L.t("shell.opens-the-panel-on-that-tab"), width: width))
        }
        return page(subtitle: L.t("settings.hotkeys.click-a-shortcut-then-press-the"), groups)
    }

    private func soundsPage() -> NSView {
        let width = Self.contentWidth
        let sounds = shell.sounds.items
        guard !sounds.isEmpty else {
            return page([settingsGroup([settingsRow(L.t("settings.sounds.no-sounds"), detail: L.t("settings.sounds.no-sounds.hint"), width: width)], width: width)])
        }
        let names = SoundRegistry.systemNames
        let rows = sounds.map { sound -> NSView in
            let current = shell.sounds.choice(for: sound.id)
            var titles = names
            var values = names
            if current.hasPrefix("/") { titles.append(SoundRegistry.title(of: current)); values.append(current) }
            titles.append(L.t("settings.sounds.choose-file"))
            let popUp = ActionPopUp(sound.title, items: titles, selected: values.firstIndex(of: current) ?? names.firstIndex(of: sound.defaultName) ?? 0) { [weak self] index in
                guard let self else { return }
                if index < values.count {
                    Analytics.setting("sound"); self.shell.sounds.choose(sound.id, values[index])
                    self.shell.sounds.play(sound.id)
                } else { self.chooseSoundFile(sound.id) }
                self.select("sounds")
            }
            let play = HoverButton(symbol: "play.fill", style: .icon, symbolSize: 11, label: L.t("settings.sounds.play", sound.title)) { [weak self] in Analytics.record("settings", "preview_sound"); self?.shell.sounds.play(sound.id) }
            play.tint = .secondaryLabelColor
            let reset = HoverButton(symbol: "arrow.uturn.backward", style: .icon, symbolSize: 12, label: L.t("settings.sounds.reset-to", sound.title, sound.defaultName)) { [weak self] in
                Analytics.setting("sound"); self?.shell.sounds.choose(sound.id, nil)
                self?.select("sounds")
            }
            reset.tint = .secondaryLabelColor
            reset.isHidden = shell.sounds.isDefault(sound.id)
            return settingsRow(sound.title, detail: sound.hint, control: row([reset, play, popUp], spacing: 2), width: width)
        }
        return page(subtitle: L.t("settings.sounds.pick-a-system-sound-or-your"), [
            settingsGroup(rows, footer: L.t("settings.sounds.sounds-follow-the-alert-volume-in"), width: width)
        ])
    }

    func refreshGameMode() { if window.isVisible, selected == "gamemode" { select("gamemode") } }

    /// Saves when the drag ends, like `SettingsSlider`.
    static func opacitySlider(_ value: Int, changed: @escaping (Int) -> Void) -> NSSlider {
        let opacity = NSSlider(value: Double(value), minValue: 30, maxValue: 100, target: nil, action: nil)
        opacity.controlSize = .small
        opacity.widthAnchor.constraint(equalToConstant: 140).isActive = true
        var last = value
        opacity.onAction { [weak opacity] in
            guard let opacity else { return }
            let value = Int(opacity.doubleValue.rounded())
            if value != last { last = value; Analytics.settingGesture("game_opacity") }
            if NSApp.currentEvent?.type != .leftMouseDragged { changed(value) }
        }
        opacity.isContinuous = true
        opacity.setAccessibilityLabel(L.t("settings.gamemode.opacity"))
        return opacity
    }

    private func gameModePage() -> NSView {
        let width = Self.contentWidth
        let game = shell.gameMode!
        let modes: [GameOverride] = [.auto, .on, .off]
        let mode = ActionPopUp(L.t("settings.gamemode.mode"), items: [L.t("settings.gamemode.auto"), L.t("settings.gamemode.force-on"), L.t("settings.gamemode.force-off")], selected: modes.firstIndex(of: game.override) ?? 0) { [weak self] index in
            Analytics.record("shell", "game_mode"); self?.shell.gameMode.override = modes[index]
        }
        let auto = ActionSwitch(L.t("settings.gamemode.automatic-detection"), value: game.settings.autoDetect) { value in Analytics.setting("game_auto_detect", enabled: value); game.set { $0.autoDetect = value } }
        let any = ActionSwitch(L.t("settings.gamemode.any-full-screen-app"), value: game.settings.anyFullScreen) { value in Analytics.setting("game_any_fullscreen", enabled: value); game.set { $0.anyFullScreen = value } }
        let opacity = Self.opacitySlider(game.settings.opacity) { value in game.set { $0.opacity = value } }
        // One switch per feature that shows something beside the notch.
        let owners = Array(Set(shell.registries.segments.items.compactMap { shell.registries.segments.owner(of: $0.id) }))
        let features = ModuleList.all.filter { owners.contains($0.id) }
        let segmentRows = features.map { info -> NSView in
            let toggle = ActionSwitch(info.title, value: !game.settings.hiddenModules.contains(info.id)) { value in
                Analytics.setting("game_segment", enabled: value)
                game.set { settings in
                    settings.hiddenModules.removeAll { $0 == info.id }
                    if !value { settings.hiddenModules.append(info.id) }
                }
            }
            return settingsRow(info.title, control: toggle, width: width)
        }
        func appList(_ title: String, _ key: WritableKeyPath<GameModeSettings, [String]>, detail: String) -> NSView {
            let running = NSWorkspace.shared.runningApplications.filter { $0.activationPolicy == .regular && $0.bundleIdentifier != nil }
                .sorted { ($0.localizedName ?? "") < ($1.localizedName ?? "") }
            let add = ActionPopUp(L.t("settings.gamemode.add-an-app"), items: [L.t("settings.gamemode.add-a-running-app")] + running.map { $0.localizedName ?? $0.bundleIdentifier! }, selected: 0) { [weak self] index in
                guard index > 0, let id = running[index - 1].bundleIdentifier else { return }
                Analytics.setting(key == \.always ? "game_always" : "game_never", enabled: true)
                game.set { settings in
                    settings.always.removeAll { $0 == id }; settings.never.removeAll { $0 == id }
                    settings[keyPath: key].append(id)
                }
                self?.select("gamemode")
            }
            var rows: [NSView] = [settingsRow(title, detail: detail, control: add, width: width)]
            for id in game.settings[keyPath: key] {
                let name = NSWorkspace.shared.urlForApplication(withBundleIdentifier: id).map { FileManager.default.displayName(atPath: $0.path).replacingOccurrences(of: ".app", with: "") } ?? id
                let remove = ActionSwitch(name, value: true) { [weak self] _ in
                    Analytics.setting(key == \.always ? "game_always" : "game_never", enabled: false)
                    game.set { $0[keyPath: key].removeAll { $0 == id } }
                    self?.select("gamemode")
                }
                rows.append(settingsRow(name, detail: id, control: remove, width: width))
            }
            return settingsGroup(rows, width: width)
        }
        return page(subtitle: L.t("settings.gamemode.while-a-game-or-full-screen"), [
            settingsGroup([
                settingsRow(L.t("settings.gamemode.mode"), detail: L.t("settings.gamemode.mode.hint", game.status), control: mode, width: width),
                settingsRow(L.t("settings.gamemode.automatic-detection"), detail: L.t("settings.gamemode.automatic-detection.hint"), control: auto, width: width),
                settingsRow(L.t("settings.gamemode.any-full-screen-app"), detail: L.t("settings.gamemode.any-full-screen-app.hint"), control: any, width: width),
                settingsRow(L.t("settings.gamemode.opacity"), detail: L.t("settings.gamemode.opacity.hint"), control: opacity, width: width)
            ], width: width),
            settingsGroup(segmentRows.isEmpty ? [settingsRow(L.t("settings.gamemode.nothing-to-show"), width: width)] : segmentRows, header: L.t("settings.gamemode.show-in-game-mode"), width: width),
            appList(L.t("settings.gamemode.always-use-game-mode"), \.always, detail: L.t("settings.gamemode.always-use-game-mode.hint")),
            appList(L.t("settings.gamemode.never-use-game-mode"), \.never, detail: L.t("settings.gamemode.never-use-game-mode.hint"))
        ])
    }

    private func chooseSoundFile(_ id: String) { Analytics.record("settings", "choose_sound");
        let panel = NSOpenPanel()
        panel.allowedContentTypes = SoundRegistry.fileTypes.compactMap { UTType(filenameExtension: $0) }
        panel.allowsMultipleSelection = false
        panel.message = L.t("settings.sounds.choose-a-sound-file")
        panel.beginSheetModal(for: window) { [weak self] response in
            guard response == .OK, let url = panel.url, let self else { return }
            self.shell.sounds.choose(id, url.path)
            self.shell.sounds.play(id)
            self.select("sounds")
        }
    }

    private func aboutPage() -> NSView {
        let width = Self.contentWidth
        let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? L.t("settings.about.version-development")
        let tile = FillView(fill: .black, stroke: NSColor(white: 1, alpha: 0.12), radius: 14)
        size(tile, width: 60, height: 60)
        let glyph = symbol("circle.lefthalf.filled", size: 26, weight: .medium, color: .white)
        glyph.translatesAutoresizingMaskIntoConstraints = false
        tile.addSubview(glyph)
        NSLayoutConstraint.activate([glyph.centerXAnchor.constraint(equalTo: tile.centerXAnchor), glyph.centerYAnchor.constraint(equalTo: tile.centerYAnchor)])
        let build = shell.updater == nil ? " · " + L.t("settings.about.development-build") : ""
        let identity = row([tile, column([label("QNotch", size: 20, weight: .bold),
                                          label(L.t("settings.about.version", version) + build, size: 12, color: .secondaryLabelColor)], spacing: 2)], spacing: 14)
        let tour = actionButton(L.t("settings.about.show-welcome-tour")) { [weak self] in _ = self?.shell.showOnboarding() }
        let quit = actionButton(L.t("settings.about.quit-qnotch")) { Analytics.record("shell", "quit"); NSApp.terminate(nil) }
        quit.identifier = NSUserInterfaceItemIdentifier("quit-qnotch")
        return column([
            identity,
            banner(),
            updatesGroup(width: width),
            settingsGroup([
                settingsRow(L.t("settings.about.quit-qnotch"), detail: L.t("settings.about.quit-qnotch.hint"), control: quit, width: width)
            ], width: width),
            settingsGroup([
                settingsRow(L.t("settings.about.welcome-tour"), detail: L.t("settings.about.welcome-tour.hint"), control: tour, width: width),
                settingsRow(L.t("settings.about.hover-the-notch"), detail: shell.general.openOnClick ? L.t("settings.about.open-on-is-set-to-click") : L.t("settings.about.hover-the-notch.hint"), width: width),
                settingsRow(L.t("settings.about.click-the-notch"), detail: shell.general.isEnabled("search") ? L.t("settings.about.opens-it-for-typing-start-typing") : L.t("settings.about.click-the-notch.hint"), width: width),
                settingsRow(L.t("settings.about.escape-or-click-outside"), detail: L.t("settings.about.escape-or-click-outside.hint"), width: width),
                settingsRow(L.t("settings.about.reopen-qnotch"), detail: L.t("settings.about.reopen-qnotch.hint"), width: width)
            ], header: L.t("settings.about.using-qnotch"), width: width)
        ], spacing: 22)
    }

    private func updatesGroup(width: CGFloat) -> NSView {
        guard let updates = shell.updater else {
            let unavailable = label(L.t("settings.updates.unavailable"), size: 12, color: .secondaryLabelColor)
            return settingsGroup([
                settingsRow(L.t("settings.updates.automatic-updates"), detail: L.t("settings.updates.automatic-updates.hint"), control: unavailable, width: width)
            ], width: width)
        }
        let sparkle = updates.updater
        let check = actionButton(L.t("settings.updates.check-now")) { Analytics.record("shell", "check_updates"); updates.check() }
        check.isEnabled = updates.canCheck
        let last = sparkle.lastUpdateCheckDate.map { L.t("settings.updates.last-checked", $0.formatted(Date.FormatStyle(date: .abbreviated, time: .shortened).locale(L.dateLocale))) } ?? L.t("settings.updates.not-checked-yet")
        let automatic = ActionSwitch(L.t("settings.updates.check-for-updates-automatically"), value: sparkle.automaticallyChecksForUpdates) { [weak self] value in
            Analytics.setting("automatic_updates", enabled: value); sparkle.automaticallyChecksForUpdates = value
            self?.select("about")
        }
        let install = ActionSwitch(L.t("settings.updates.download-and-install-automatically"), value: sparkle.automaticallyDownloadsUpdates) { value in
            Analytics.setting("automatic_install", enabled: value); sparkle.automaticallyDownloadsUpdates = value
        }
        install.isEnabled = sparkle.automaticallyChecksForUpdates
        let beta = ActionSwitch(L.t("settings.updates.beta-versions"), value: shell.general.betaUpdates) { [weak self] value in
            Analytics.setting("beta_updates", enabled: value); self?.shell.updateGeneral { $0.betaUpdates = value }
        }
        return settingsGroup([
            settingsRow(L.t("settings.updates.check-for-updates"), detail: last, control: check, width: width),
            settingsRow(L.t("settings.updates.check-automatically"), detail: L.t("settings.updates.check-automatically.hint"), control: automatic, width: width),
            settingsRow(L.t("settings.updates.install-automatically"), detail: L.t("settings.updates.install-automatically.hint"), control: install, width: width),
            settingsRow(L.t("settings.updates.beta-versions"), detail: L.t("settings.updates.beta-versions.hint"), control: beta, width: width)
        ], header: L.t("settings.updates.title"), width: width)
    }

    private func featureRow(_ title: String, detail: String, symbol name: String, tint: NSColor, control: NSView?, width: CGFloat) -> NSView {
        let icon = iconTile(name, tint: tint, size: 28)
        let rowView = settingsRow(title, detail: detail, control: control, width: width - 40)
        let wrap = row([icon, rowView], spacing: 0)
        let container = NSView()
        embed(wrap, in: container, inset: NSEdgeInsets(top: 0, left: 14, bottom: 0, right: 0), fill: true)
        rowView.trailingAnchor.constraint(equalTo: container.trailingAnchor).isActive = true
        return container
    }

    private func banner() -> NSView {
        let text = label("", size: 12)
        text.preferredMaxLayoutWidth = Self.contentWidth - 60
        issue = text
        let box = FillView(fill: NSColor.systemOrange.withAlphaComponent(0.12), stroke: NSColor.systemOrange.withAlphaComponent(0.3), radius: 10)
        let content = row([symbol("exclamationmark.triangle.fill", size: 14, color: .systemOrange), text], spacing: 10)
        embed(content, in: box, inset: NSEdgeInsets(top: 10, left: 12, bottom: 10, right: 12), fill: true)
        box.widthAnchor.constraint(equalToConstant: Self.contentWidth).isActive = true
        issueBanner = box
        return box
    }

    func controlTextDidEndEditing(_ notification: Notification) {
        if let field = notification.object as? NSTextField, field.accessibilityLabel() == L.t("settings.appearance.display-name") { nameChanged(field) }
    }

    // MARK: Diagnostics

    /// Snapshot names of every page: settings-<section id>, `module.` dropped.
    var snapshotNames: [String] { pages.map { "settings-" + $0.id.replacingOccurrences(of: "module.", with: "") } }

    /// Hands every page to `write` with its snapshot name, without showing the window. Pages are
    /// rendered from their document view: the window's own scroll and sidebar materials are
    /// composited by the system and are not reproduced by view caching on every macOS release.
    /// `problem` gets a page whose sidebar row cannot scroll into view.
    func snapshotPages(_ write: (String, NSView?) -> Void, problem: (String, String) -> Void) {
        let original = selected
        rebuildNavigation()
        for (page, name) in zip(pages, snapshotNames) {
            display(page, snapshot: true)
            window.contentView?.layoutSubtreeIfNeeded()
            // With every feature on, the page list is taller than the sidebar: each row must scroll into view.
            if let row = rows[page.id] {
                let frame = row.convert(row.bounds, to: navigationScroll.contentView)
                if !navigationScroll.contentView.bounds.insetBy(dx: 0, dy: -0.5).contains(frame) { problem(name, "the sidebar cannot show \(page.title)") }
            }
            write(name, scroll.documentView)
        }
        if let page = pages.first(where: { $0.id == original }) { display(page) }
    }
}

func iconTile(_ name: String, tint: NSColor, size side: CGFloat = 22) -> NSView {
    let tile = FillView(fill: tint, radius: side * 0.26)
    size(tile, width: side, height: side)
    let glyph = symbol(name, size: side * 0.52, weight: .semibold, color: .white)
    glyph.translatesAutoresizingMaskIntoConstraints = false
    tile.addSubview(glyph)
    NSLayoutConstraint.activate([glyph.centerXAnchor.constraint(equalTo: tile.centerXAnchor), glyph.centerYAnchor.constraint(equalTo: tile.centerYAnchor)])
    return tile
}

/// Sidebar item: tinted icon tile and title; accent fill when selected.
private final class NavRow: NSButton, OutlineRoleProviding {
    var isSelected = false { didSet { refresh() } }
    private let background = FillView(radius: 7)
    private let text: NSTextField
    private let handler: () -> Void
    private var hovering = false
    private var tracking: NSTrackingArea?

    init(title: String, symbol name: String, tint: NSColor, action: @escaping () -> Void) {
        handler = action
        text = line(title, size: 13)
        super.init(frame: .zero)
        self.title = ""
        isBordered = false
        setButtonType(.momentaryChange)
        target = self
        self.action = #selector(invoke)
        setAccessibilityLabel(title)
        let content = row([iconTile(name, tint: tint), text], spacing: 9)
        for view in [background, content] as [NSView] {
            view.translatesAutoresizingMaskIntoConstraints = false
            addSubview(view)
        }
        NSLayoutConstraint.activate([
            background.leadingAnchor.constraint(equalTo: leadingAnchor), background.trailingAnchor.constraint(equalTo: trailingAnchor),
            background.topAnchor.constraint(equalTo: topAnchor), background.bottomAnchor.constraint(equalTo: bottomAnchor),
            content.leadingAnchor.constraint(equalTo: leadingAnchor, constant: 8),
            content.centerYAnchor.constraint(equalTo: centerYAnchor),
            heightAnchor.constraint(equalToConstant: 32)
        ])
        refresh()
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
    @objc private func invoke() { handler() }
    var outlineRole: Outline.Role? { .item }
    override func isAccessibilitySelected() -> Bool { isSelected }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        if let tracking { removeTrackingArea(tracking) }
        let area = NSTrackingArea(rect: .zero, options: [.mouseEnteredAndExited, .activeInKeyWindow, .inVisibleRect], owner: self)
        tracking = area
        addTrackingArea(area)
        // Scrolling can replace the tracking area without sending an exit to the old row.
        let inside = window.map { $0.isKeyWindow && visibleRect.contains(convert($0.mouseLocationOutsideOfEventStream, from: nil)) } ?? false
        if hovering != inside { hovering = inside; refresh() }
    }

    override func mouseEntered(with event: NSEvent) { hovering = true; refresh() }
    override func mouseExited(with event: NSEvent) { hovering = false; refresh() }

    private func refresh() {
        background.setFill(isSelected ? .controlAccentColor : hovering ? NSColor.labelColor.withAlphaComponent(0.06) : nil, animated: false)
        text.textColor = isSelected ? .white : .labelColor
        text.font = .systemFont(ofSize: 13, weight: isSelected ? .medium : .regular)
        setAccessibilityValue(isSelected ? L.t("shell.selected") : nil)
    }
}

/// Slider with a live "120 ms" readout; saves when the drag ends (not on every pixel) and records the
/// change of `target` once per gesture.
final class SettingsSlider: NSStackView {
    let slider: NSSlider
    private let readout = NSTextField(labelWithString: "")
    private let target: String
    private let step: Int
    private var shown: Int
    private let changed: (Int) -> Void

    init(_ title: String, target: String, value: Int, range: ClosedRange<Int>, step: Int, changed: @escaping (Int) -> Void) {
        slider = NSSlider(value: Double(value), minValue: Double(range.lowerBound), maxValue: Double(range.upperBound), target: nil, action: nil)
        self.target = target
        self.step = step
        self.changed = changed
        shown = value
        super.init(frame: .zero)
        orientation = .horizontal
        spacing = 8
        slider.isContinuous = true
        slider.controlSize = .small
        slider.target = self
        slider.action = #selector(moved)
        slider.setAccessibilityLabel(title)
        slider.widthAnchor.constraint(equalToConstant: 120).isActive = true
        readout.font = .monospacedDigitSystemFont(ofSize: 12, weight: .regular)
        readout.textColor = .secondaryLabelColor
        readout.alignment = .right
        readout.widthAnchor.constraint(equalToConstant: 58).isActive = true
        addArrangedSubview(slider)
        addArrangedSubview(readout)
        show(value)
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    private var snapped: Int { Int((slider.doubleValue / Double(step)).rounded()) * step }
    private func show(_ value: Int) {
        shown = value
        readout.stringValue = "\(value) ms"
        slider.setAccessibilityValue(L.p("settings.general.milliseconds", value))
    }

    @objc private func moved() { follow(dragging: NSApp.currentEvent?.type == .leftMouseDragged) }

    func follow(dragging: Bool) {
        let value = snapped
        if value != shown { Analytics.settingGesture(target) }
        show(value)
        if !dragging { slider.doubleValue = Double(value); changed(value) }
    }
}

/// "Automatic" plus the Windows accent swatches, as round buttons.
private final class AccentPicker: NSStackView {
    init(selected: String?, changed: @escaping (String?) -> Void) {
        super.init(frame: .zero)
        orientation = .horizontal
        spacing = 6
        let options: [(String?, NSColor, String)] = [(nil, .controlAccentColor, L.t("settings.appearance.automatic"))] +
            GeneralSettings.accents.map { ($0, Palette.hex($0) ?? .systemBlue, $0) }
        for (value, color, title) in options {
            let button = AccentSwatch(color: color, multicolor: value == nil, selected: value == selected, label: title) { changed(value) }
            addArrangedSubview(button)
        }
        setAccessibilityElement(true)
        setAccessibilityRole(.radioGroup)
        setAccessibilityLabel(L.t("settings.appearance.accent-color"))
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
}

/// A radio-style choice: outlines read it as a checked `Toggle` when chosen.
private final class AccentSwatch: NSButton, OutlineRoleProviding {
    private let handler: () -> Void
    private let chosen: Bool
    init(color: NSColor, multicolor: Bool, selected: Bool, label: String, action: @escaping () -> Void) {
        handler = action
        chosen = selected
        super.init(frame: .zero)
        title = ""
        isBordered = false
        wantsLayer = true
        size(self, width: 18, height: 18)
        layer?.cornerRadius = 9
        if multicolor {
            let gradient = CAGradientLayer()
            gradient.type = .conic
            gradient.colors = [NSColor.systemRed, .systemOrange, .systemYellow, .systemGreen, .systemBlue, .systemPurple, .systemRed].map(\.cgColor)
            gradient.startPoint = CGPoint(x: 0.5, y: 0.5)
            gradient.endPoint = CGPoint(x: 0.5, y: 0)
            gradient.frame = CGRect(x: 0, y: 0, width: 18, height: 18)
            gradient.cornerRadius = 9
            layer?.addSublayer(gradient)
        } else {
            layer?.backgroundColor = color.cgColor
        }
        layer?.borderWidth = selected ? 2 : 0.5
        layer?.borderColor = selected ? NSColor.labelColor.withAlphaComponent(0.85).cgColor : NSColor.black.withAlphaComponent(0.15).cgColor
        target = self
        self.action = #selector(invoke)
        toolTip = label
        setAccessibilityLabel(label)
        setAccessibilityRole(.radioButton)
        setAccessibilityValue(NSNumber(value: selected ? 1 : 0))
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
    @objc private func invoke() { handler() }
    var outlineRole: Outline.Role? { .toggle }
    var outlineChecked: Bool? { chosen }
}
