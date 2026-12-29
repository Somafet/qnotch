import AppKit
import QNotchMacCore

/// Status dot and "api needs you" / "2 working" in the right wing; hidden while nothing runs.
final class AgentPillView: NSStackView, KeySegment {
    private(set) var needsAttention = false
    var onAccentKey = false { didSet { if oldValue != onAccentKey { applyInk() } } }
    private func applyInk() {
        let alert = onAccentKey ? Palette.onAccent : Palette.status(.systemOrange)
        text.textColor = needsAttention ? alert : Palette.textPrimary
        dot.fill = needsAttention ? alert : Palette.accent
    }
    private let dot = FillView(fill: Palette.accent, radius: 3.5)
    private let text = line("", size: 12, weight: .semibold, color: Palette.textPrimary)
    init() {
        super.init(frame: .zero)
        orientation = .horizontal
        spacing = 5
        size(dot, width: 7, height: 7)
        text.widthAnchor.constraint(lessThanOrEqualToConstant: 110).isActive = true
        [dot, text].forEach(addArrangedSubview)
        identifier = NSUserInterfaceItemIdentifier("agents-segment")
        setAccessibilityElement(true)
        setAccessibilityRole(.staticText)
        isHidden = true
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
    func update(text value: String?, needsYou: Bool) {
        isHidden = value == nil
        text.stringValue = value ?? ""
        needsAttention = needsYou
        applyInk()
        setAccessibilityLabel(value.map { L.t("agents.agents-summary", $0) })
    }
}

final class AgentsTabView: NSView {
    private weak var module: AgentsModule?
    private let list = NSStackView()
    private let header = line("", size: 11, color: Palette.textTertiary)
    private let emptyView: NSView

    init(module: AgentsModule) {
        self.module = module
        emptyView = placeholder(symbol: "sparkles", title: L.t("agents.no-agents-running"), detail: AgentConnectionText.empty(connected: []).detail,
                                action: (L.t("agents.open-settings"), { [weak module] in module?.contextShell?.openSettings(section: "agents") }))
        super.init(frame: .zero)
        list.orientation = .vertical
        list.alignment = .leading
        list.spacing = 6
        let scroll = PanelScrollView()
        let document = FlippedView()
        document.translatesAutoresizingMaskIntoConstraints = false
        embed(list, in: document, inset: 0)
        scroll.documentView = document
        scroll.drawsBackground = false
        scroll.hasVerticalScroller = true
        scroll.autohidesScrollers = true
        scroll.scrollerStyle = .overlay
        let stack = column([header, scroll], spacing: 8)
        embed(stack, in: self, inset: 0, fill: true)
        scroll.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true
        NSLayoutConstraint.activate([
            document.leadingAnchor.constraint(equalTo: scroll.contentView.leadingAnchor),
            document.trailingAnchor.constraint(equalTo: scroll.contentView.trailingAnchor),
            document.topAnchor.constraint(equalTo: scroll.contentView.topAnchor)
        ])
        list.widthAnchor.constraint(equalTo: document.widthAnchor).isActive = true
        embed(emptyView, in: self, inset: 0, fill: true)
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    func reload() {
        guard let module else { return }
        list.arrangedSubviews.forEach { $0.removeFromSuperview() }
        let leftRunning = module.groups.filter(\.group.leftRunning)
        emptyView.isHidden = !module.board.sessions.isEmpty || !leftRunning.isEmpty
        // Nothing connected, connected but no event yet, events have arrived. The files are read only while this shows.
        if !emptyView.isHidden, let texts = (emptyView.subviews.first as? NSStackView)?.arrangedSubviews.compactMap({ $0 as? NSTextField }), texts.count == 2 {
            let empty = AgentConnectionText.empty(connected: module.connectedKinds())
            texts[0].stringValue = empty.title
            texts[1].stringValue = empty.detail
            texts[1].lineBreakMode = .byWordWrapping
            texts[1].maximumNumberOfLines = 0
            texts[1].alignment = .center
            texts[1].preferredMaxLayoutWidth = 520
        }
        let today = module.today
        let showCost = module.settings.showCost
        header.stringValue = today.tokens == 0 ? "" : showCost ? L.t("agents.today-tokens-at-api-prices", AgentUsage.tokens(today.tokens), today.costText) : L.t("agents.today-tokens", AgentUsage.tokens(today.tokens))
        header.toolTip = showCost ? L.t("agents.todays-tokens-at-api-list-prices.tip") : L.t("agents.todays-tokens-from-claude-code-transcripts.tip")
        header.isHidden = today.tokens == 0
        for session in module.board.sessions {
            let row = SessionRow(session: session, module: module)
            list.addArrangedSubview(row)
            row.widthAnchor.constraint(equalTo: list.widthAnchor).isActive = true
            for group in module.groups where group.group.session == session.id {
                let view = GroupRow(group: group, module: module)
                list.addArrangedSubview(view)
                view.widthAnchor.constraint(equalTo: list.widthAnchor).isActive = true
            }
        }
        if !leftRunning.isEmpty {
            list.addArrangedSubview(line(L.t("agents.left-running"), size: 12, weight: .semibold, color: Palette.textSecondary))
            for group in leftRunning {
                let view = GroupRow(group: group, module: module)
                list.addArrangedSubview(view)
                view.widthAnchor.constraint(equalTo: list.widthAnchor).isActive = true
            }
        }
    }
}

/// A process group an agent started: its command, memory, CPU and ports, and Stop (confirmed).
private final class GroupRow: NSView {
    private var confirming = false
    private weak var module: AgentsModule?
    private let group: AgentProcessGroup
    private let buttons = NSStackView()

    init(group: AgentProcessGroup, module: AgentsModule) {
        self.group = group
        self.module = module
        super.init(frame: .zero)
        let icon = symbol(group.group.leftRunning ? "exclamationmark.circle" : "terminal", size: 11, weight: .medium,
                          color: group.group.leftRunning ? .systemOrange : Palette.textTertiary)
        let command = line(group.group.label, size: 11, weight: .medium, color: Palette.textSecondary)
        command.font = .monospacedSystemFont(ofSize: 11, weight: .medium)
        let detail = line((group.group.leftRunning && !group.group.project.isEmpty ? group.group.project + " · " : "") + group.summary, size: 10, color: Palette.textTertiary)
        let text = column([command, detail], spacing: 1)
        text.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        buttons.orientation = .horizontal
        buttons.spacing = 4
        let layout = row([icon, text, spacer(), buttons], spacing: 8)
        embed(layout, in: self, inset: NSEdgeInsets(top: 2, left: 28, bottom: 2, right: 8), fill: true)
        showButtons()
        setAccessibilityElement(true)
        setAccessibilityRole(.group)
        setAccessibilityLabel("\(group.group.label). \(group.summary)")
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    private func showButtons() {
        buttons.arrangedSubviews.forEach { $0.removeFromSuperview() }
        if confirming {
            buttons.addArrangedSubview(HoverButton(L.t("agents.stop"), style: .accent) { [weak self] in
                guard let self else { return }
                self.module?.stopGroup(self.group)
            })
            buttons.addArrangedSubview(HoverButton(L.t("agents.cancel"), style: .plain) { [weak self] in self?.confirming = false; self?.showButtons() })
        } else {
            buttons.addArrangedSubview(HoverButton(L.t("agents.stop"), style: .plain) { [weak self] in self?.confirming = true; self?.showButtons() })
        }
    }
}

private final class SessionRow: FillView {
    init(session: AgentSession, module: AgentsModule) {
        let color: NSColor = switch session.status {
        case .needsYou: Palette.status(.systemOrange)
        case .working: Palette.accent
        case .done: Palette.status(.systemGreen)
        case .ready: Palette.textTertiary
        }
        super.init(fill: session.status == .needsYou ? NSColor.systemOrange.withAlphaComponent(0.08) : Palette.card,
                   stroke: session.status == .needsYou ? NSColor.systemOrange.withAlphaComponent(0.4) : Palette.stroke, radius: 10)
        let dot = FillView(fill: color, radius: 4)
        size(dot, width: 8, height: 8)
        let title = line(session.displayTitle, size: 13, weight: .semibold, color: Palette.textPrimary)
        let detail = AgentsModule.meta(session, doing: true)
        let meta = line(detail, size: 11, color: session.status == .needsYou ? Palette.status(.systemOrange) : Palette.textTertiary)
        meta.setContentCompressionResistancePriority(.init(749), for: .horizontal) // a long line is cut at its end, not the project or the buttons
        var subtitle = [meta]
        if !session.title.isEmpty { subtitle.insert(line(session.name + " ·", size: 11, color: Palette.textTertiary), at: 0) }
        let text = column([title, row(subtitle, spacing: 4)], spacing: 2)
        var buttons: [NSView] = []
        if let usage = module.usage[session.id]?.today, usage.tokens > 0 {
            let tokens = line(L.t("agents.tokens", AgentUsage.tokens(usage.tokens)), size: module.settings.showCost ? 10 : 11, color: Palette.textTertiary)
            tokens.alignment = .right
            if module.settings.showCost {
                let cost = line(usage.costText, size: 12, weight: .medium, color: Palette.textPrimary)
                cost.alignment = .right
                let usageColumn = column([cost, tokens], spacing: 0, alignment: .trailing)
                usageColumn.toolTip = L.t("agents.today-total", usage.text) + "\n" + L.t("agents.at-api-list-prices-a-pro")
                buttons.append(usageColumn)
            } else { buttons.append(tokens) }
        }
        if session.pid != nil || session.link != nil {
            buttons.append(HoverButton(session.link != nil ? L.t("agents.open") : L.t("agents.show"), style: session.status == .needsYou ? .accent : .plain) { [weak module] in module?.show(session) })
        }
        if session.status == .done || session.status == .ready {
            buttons.append(HoverButton(symbol: "xmark", style: .icon, symbolSize: 10, label: L.t("agents.clear")) { [weak module] in module?.dismiss(session) })
        }
        let layout = row([dot, text, spacer()] + buttons, spacing: 10)
        embed(layout, in: self, inset: NSEdgeInsets(top: 10, left: 12, bottom: 10, right: 8), fill: true)
        setAccessibilityElement(true)
        setAccessibilityRole(.group)
        setAccessibilityLabel("\(session.displayTitle). \(session.title.isEmpty ? "" : session.name + " · ")\(detail)")
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
}

extension AgentsModule {
    func makeSettings() -> NSView {
        let width = SettingsController.contentWidth
        let rows = Self.connections.map { connection -> NSView in
            let status = Self.status(connection)
            let detail: String
            var color: NSColor?
            var buttons: [NSView] = []
            switch status {
            case .connected:
                (detail, color) = connectionLine(connection)
                buttons.append(actionButton(L.t("agents.disconnect")) { [weak self] in self?.toggle(connection, false) })
            case .otherCopy(let path):
                detail = L.t("agents.connected-to-another-copy-of-qnotch", path)
                buttons.append(actionButton(L.t("agents.use-this-copy")) { [weak self] in self?.toggle(connection, true) })
                buttons.append(actionButton(L.t("agents.disconnect")) { [weak self] in self?.toggle(connection, false) })
            case .notInstalled:
                detail = L.t("agents.adds-hooks-to-your-own-hooks", connection.path.path.replacingOccurrences(of: NSHomeDirectory(), with: "~"))
                buttons.append(actionButton(L.t("agents.connect")) { [weak self] in self?.toggle(connection, true) })
            case .error(let message):
                detail = L.t("agents.could-not-read", connection.fileName, message)
            }
            return settingsRow(connection.title, detail: detail, control: row(buttons, spacing: 6), width: width) { [weak self] label in
                guard let color else { return }
                label.textColor = color
                self?.registerConnectionLine(label, for: connection) // the first event turns waiting into receiving while this page is open
            }
        }
        let needs = ActionSwitch(L.t("agents.sound-when-an-agent-needs-you"), value: settings.soundNeedsYou) { [weak self] value in Analytics.setting("agents_sound_needs_you", enabled: value); self?.set { $0.soundNeedsYou = value } }
        let done = ActionSwitch(L.t("agents.sound-when-an-agent-finishes"), value: settings.soundDone) { [weak self] value in Analytics.setting("agents_sound_done", enabled: value); self?.set { $0.soundDone = value } }
        let cost = ActionSwitch(L.t("agents.show-api-cost"), value: settings.showCost) { [weak self] value in Analytics.setting("agents_show_cost", enabled: value); self?.set { $0.showCost = value } }
        return column([
            settingsGroup(rows.isEmpty ? [settingsRow(L.t("agents.no-agents-found"), detail: L.t("agents.no-agents-found.hint"), width: width)] : rows,
                          header: L.t("agents.connections"),
                          footer: L.t("agents.connect-adds-qnotchs-hooks-to-the"),
                          width: width),
            settingsGroup([
                settingsRow(L.t("agents.sound-when-an-agent-needs-you"), detail: L.t("agents.sound-when-an-agent-needs-you.hint"), control: needs, width: width),
                settingsRow(L.t("agents.sound-when-an-agent-finishes"), detail: L.t("agents.sound-when-an-agent-finishes.hint"), control: done, width: width)
            ], header: L.t("agents.alerts"), width: width),
            settingsGroup([
                settingsRow(L.t("agents.show-api-cost"), detail: L.t("agents.show-api-cost.hint"), control: cost, width: width)
            ], header: L.t("agents.usage"), footer: L.t("agents.tokens-are-read-from-claude-code"), width: width)
        ], spacing: 22)
    }

    private func toggle(_ connection: Connection, _ on: Bool) { Analytics.record("agents", on ? "connect" : "disconnect", target: connection.file.kind.target)
        if Self.change(connection, connect: on) { connectionChanged(connection.file.kind) }
        contextShell?.openSettings(section: "agents")
    }

    /// Settings' Connect and Disconnect, also used by the welcome tour: the same file changes,
    /// backup and messages.
    @discardableResult
    static func change(_ connection: Connection, connect on: Bool) -> Bool {
        do {
            try setConnected(connection, on)
            return true
        } catch {
            let alert = NSAlert()
            alert.messageText = on ? L.t("agents.qnotch-could-not-connect", connection.title) : L.t("agents.qnotch-could-not-disconnect", connection.title)
            alert.informativeText = "\(error)"
            alert.runModal()
            return false
        }
    }

    /// The welcome tour's Connect row: Connect for each installed agent (its folder exists).
    static func setupRow(_ context: ModuleSetupContext) -> NSView? {
        let installed = connections.filter { FileManager.default.fileExists(atPath: $0.directory.path) }
        return installed.isEmpty ? nil : AgentsSetupView(connections: installed, context: context)
    }
}

/// One line per installed agent: its status and Connect (or Use This Copy).
final class AgentsSetupView: NSStackView {
    private let connections: [AgentsModule.Connection]
    private let context: ModuleSetupContext

    init(connections: [AgentsModule.Connection], context: ModuleSetupContext) {
        self.connections = connections
        self.context = context
        super.init(frame: .zero)
        orientation = .vertical
        alignment = .leading
        spacing = 6
        reload()
    }
    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    /// `connected`: the title just connected; its line turns green and its check pops.
    private func reload(connected: String? = nil) {
        arrangedSubviews.forEach { $0.removeFromSuperview() }
        var pops: [NSView] = []
        for connection in connections {
            let text: String
            var action: HoverButton?
            var tone: NSColor?
            switch AgentsModule.status(connection) {
            case .connected:
                // Hooks added is not the same as events arriving: orange until one has, then green.
                let line = AgentConnectionText.connected(connection.file.kind, seen: AgentsModule.seen(connection.file.kind, in: context))
                (text, tone) = (line.text, line.receiving ? .systemGreen : .systemOrange)
            case .otherCopy:
                text = L.t("agents.setup.is-connected-to-another-copy-of-qnotch", connection.title)
                action = HoverButton(L.t("agents.use-this-copy"), style: .plain) { [weak self] in self?.connect(connection) }
            case .notInstalled:
                text = L.t("agents.setup.not-connected", connection.title)
                action = HoverButton(L.t("agents.setup.connect", connection.title), style: .plain) { [weak self] in self?.connect(connection) }
            case .error(let message):
                text = L.t("agents.setup.could-not-read", connection.fileName, message)
            }
            action?.pressScale = 0.97
            let status = setupStatus(text)
            var views: [NSView] = [status, spacer()]
            if let tone { status.textColor = tone }
            if connection.title == connected, action == nil {
                // Connect worked: the check pops, and the line stays orange until an event arrives.
                let check = symbol("checkmark.circle.fill", size: 13, weight: .semibold, color: .systemGreen)
                views.insert(check, at: 0)
                pops.append(check)
            }
            if let action { views.append(action) }
            addArrangedSubview(row(views, spacing: 10))
        }
        for view in arrangedSubviews { view.widthAnchor.constraint(equalTo: widthAnchor).isActive = true }
        guard !pops.isEmpty else { return }
        layoutSubtreeIfNeeded()
        pops.forEach { Motion.pop($0) }
    }

    private func connect(_ connection: AgentsModule.Connection) { Analytics.withSurface("onboarding") { Analytics.record("agents", "connect", target: connection.file.kind.target) };
        let done = AgentsModule.change(connection, connect: true)
        if done { AgentsModule.connectionChanged(connection.file.kind, in: context) }
        reload(connected: done ? connection.title : nil)
    }
}
